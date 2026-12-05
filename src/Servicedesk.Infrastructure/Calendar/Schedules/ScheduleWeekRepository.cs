using Dapper;
using Npgsql;

namespace Servicedesk.Infrastructure.Calendar.Schedules;

public abstract record ScheduleWeekSaveResult
{
    public sealed record Saved(Guid Id) : ScheduleWeekSaveResult;
    public sealed record NotFound : ScheduleWeekSaveResult;
    public sealed record Conflict : ScheduleWeekSaveResult;
    /// A week for this template and Monday already exists.
    public sealed record Duplicate(Guid ExistingId) : ScheduleWeekSaveResult;
    public sealed record Rejected(string Error) : ScheduleWeekSaveResult;
}

public interface IScheduleWeekRepository
{
    Task<IReadOnlyList<ScheduleWeekRow>> ListAsync(DateOnly from, DateOnly to, CancellationToken ct);
    Task<ScheduleWeekRow?> GetAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<ScheduleAppointmentRow>> ListAppointmentsAsync(Guid weekId, CancellationToken ct);
    Task<ScheduleWeekSaveResult> CreateAsync(Guid templateId, DateOnly weekStart, string name,
        IReadOnlyList<PlannedAppointment> appointments, Guid userId, CancellationToken ct);
    /// Applies the edited grid under the week's row lock when
    /// <paramref name="expectedVersion"/> is still current, then brings the
    /// Outlook sync rows in line (<see cref="ScheduleEventSql"/>).
    Task<ScheduleWeekSaveResult> SaveAsync(Guid id, int expectedVersion, string name,
        IReadOnlyList<PlannedAppointment> appointments, Guid userId, CancellationToken ct);
    /// Deletes the week; appointments that have not ended yet are cancelled
    /// in Outlook, the ones that already ended stay there as history.
    Task<bool> DeleteAsync(Guid id, CancellationToken ct);
}

public sealed class ScheduleWeekRepository : IScheduleWeekRepository
{
    private readonly NpgsqlDataSource _ds;

    public ScheduleWeekRepository(NpgsqlDataSource ds) => _ds = ds;

    private const string WeekSelect = """
        SELECT w.id AS Id, w.template_id AS TemplateId, t.name AS TemplateName, w.week_start AS WeekStart,
               w.name AS Name, w.version AS Version, w.updated_utc AS UpdatedUtc,
               COALESCE(NULLIF(u.display_name, ''), u.email::text) AS UpdatedByName,
               (SELECT COUNT(*)::int FROM calendar_schedule_appointments a WHERE a.week_id = w.id) AS AppointmentCount,
               (SELECT COUNT(*)::int FROM calendar_schedule_appointments a WHERE a.week_id = w.id AND a.user_id IS NULL) AS UnassignedCount,
               (SELECT COUNT(*)::int FROM calendar_schedule_events e
                 WHERE e.week_id = w.id AND e.status IN ('Pending','CancelPending')) AS PendingCount,
               (SELECT COUNT(*)::int FROM calendar_schedule_events e
                 WHERE e.week_id = w.id AND e.status = 'Failed') AS FailedCount
        FROM calendar_schedule_weeks w
        LEFT JOIN calendar_schedule_templates t ON t.id = w.template_id
        LEFT JOIN users u ON u.id = w.updated_by_user_id
        """;

    public async Task<IReadOnlyList<ScheduleWeekRow>> ListAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        await using var c = await _ds.OpenConnectionAsync(ct);
        var rows = await c.QueryAsync<ScheduleWeekRow>(new CommandDefinition(
            WeekSelect + " WHERE w.week_start BETWEEN @from AND @to ORDER BY w.week_start DESC, lower(w.name), w.id LIMIT 500",
            new { from, to }, cancellationToken: ct));
        return rows.ToList();
    }

    public async Task<ScheduleWeekRow?> GetAsync(Guid id, CancellationToken ct)
    {
        await using var c = await _ds.OpenConnectionAsync(ct);
        return await c.QuerySingleOrDefaultAsync<ScheduleWeekRow>(new CommandDefinition(
            WeekSelect + " WHERE w.id = @id", new { id }, cancellationToken: ct));
    }

    private const string AppointmentSelect = """
        SELECT a.id AS Id, a.week_id AS WeekId, a.day AS Day, a.sort AS Sort, a.title AS Title,
               a.start_utc AS StartUtc, a.end_utc AS EndUtc, a.body_html AS BodyHtml, a.user_id AS UserId,
               COALESCE(NULLIF(u.display_name, ''), u.email::text) AS UserName, a.version AS Version
        FROM calendar_schedule_appointments a
        LEFT JOIN users u ON u.id = a.user_id
        """;

    public async Task<IReadOnlyList<ScheduleAppointmentRow>> ListAppointmentsAsync(Guid weekId, CancellationToken ct)
    {
        await using var c = await _ds.OpenConnectionAsync(ct);
        var rows = await c.QueryAsync<ScheduleAppointmentRow>(new CommandDefinition(
            AppointmentSelect + " WHERE a.week_id = @weekId ORDER BY a.day, a.sort, a.start_utc, a.id",
            new { weekId }, cancellationToken: ct));
        return rows.ToList();
    }

    public async Task<ScheduleWeekSaveResult> CreateAsync(Guid templateId, DateOnly weekStart, string name,
        IReadOnlyList<PlannedAppointment> appointments, Guid userId, CancellationToken ct)
    {
        var diff = ScheduleWeekDiff.Compute(Array.Empty<ScheduleAppointmentRow>(), appointments, DateTime.UtcNow);
        if (diff.Error is { } error) return new ScheduleWeekSaveResult.Rejected(error);

        await using var c = await _ds.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var id = await c.ExecuteScalarAsync<Guid?>(new CommandDefinition("""
            INSERT INTO calendar_schedule_weeks (template_id, week_start, name, created_by_user_id, updated_by_user_id)
            VALUES (@templateId, @weekStart, @name, @userId, @userId)
            ON CONFLICT (template_id, week_start) WHERE template_id IS NOT NULL DO NOTHING
            RETURNING id
            """, new { templateId, weekStart, name, userId }, tx, cancellationToken: ct));
        if (id is null)
        {
            await tx.RollbackAsync(ct);
            var existing = await c.ExecuteScalarAsync<Guid>(new CommandDefinition(
                "SELECT id FROM calendar_schedule_weeks WHERE template_id = @templateId AND week_start = @weekStart",
                new { templateId, weekStart }, cancellationToken: ct));
            return new ScheduleWeekSaveResult.Duplicate(existing);
        }
        foreach (var a in diff.Inserts) await InsertAsync(c, tx, id.Value, a, ct);
        await ScheduleEventSql.ReconcileWeekAsync(c, tx, id.Value, ct);
        await tx.CommitAsync(ct);
        return new ScheduleWeekSaveResult.Saved(id.Value);
    }

    public async Task<ScheduleWeekSaveResult> SaveAsync(Guid id, int expectedVersion, string name,
        IReadOnlyList<PlannedAppointment> appointments, Guid userId, CancellationToken ct)
    {
        await using var c = await _ds.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var version = await c.ExecuteScalarAsync<int?>(new CommandDefinition(
            "SELECT version FROM calendar_schedule_weeks WHERE id = @id FOR UPDATE", new { id }, tx, cancellationToken: ct));
        if (version is null) return new ScheduleWeekSaveResult.NotFound();
        if (version != expectedVersion) return new ScheduleWeekSaveResult.Conflict();

        var existing = (await c.QueryAsync<ScheduleAppointmentRow>(new CommandDefinition(
            AppointmentSelect + " WHERE a.week_id = @id", new { id }, tx, cancellationToken: ct))).ToList();
        var diff = ScheduleWeekDiff.Compute(existing, appointments, DateTime.UtcNow);
        if (diff.Error is { } error) return new ScheduleWeekSaveResult.Rejected(error);

        foreach (var d in diff.Deletes)
            await c.ExecuteAsync(new CommandDefinition(
                "DELETE FROM calendar_schedule_appointments WHERE id = @id", new { id = d.Id }, tx, cancellationToken: ct));
        foreach (var u in diff.Updates)
            await c.ExecuteAsync(new CommandDefinition("""
                UPDATE calendar_schedule_appointments
                   SET day = @day, sort = @sort, title = @title, start_utc = @start, end_utc = @end, body_html = @body,
                       user_id = @userId, version = version + CASE WHEN @bump THEN 1 ELSE 0 END, updated_utc = now()
                 WHERE id = @id
                """, new
                {
                    id = u.Existing.Id, day = u.Desired.Day, sort = u.Desired.Sort, title = u.Desired.Title,
                    start = u.Desired.StartUtc, end = u.Desired.EndUtc, body = u.Desired.BodyHtml,
                    userId = u.Desired.UserId, bump = u.ContentChanged,
                }, tx, cancellationToken: ct));
        foreach (var a in diff.Inserts) await InsertAsync(c, tx, id, a, ct);

        await c.ExecuteAsync(new CommandDefinition("""
            UPDATE calendar_schedule_weeks
               SET name = @name, version = version + 1, updated_by_user_id = @userId, updated_utc = now()
             WHERE id = @id
            """, new { id, name, userId }, tx, cancellationToken: ct));
        await ScheduleEventSql.ReconcileWeekAsync(c, tx, id, ct);
        await tx.CommitAsync(ct);
        return new ScheduleWeekSaveResult.Saved(id);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct)
    {
        await using var c = await _ds.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var exists = await c.ExecuteScalarAsync<Guid?>(new CommandDefinition(
            "SELECT id FROM calendar_schedule_weeks WHERE id = @id FOR UPDATE", new { id }, tx, cancellationToken: ct));
        if (exists is null) return false;
        await ScheduleEventSql.CancelUpcomingAsync(c, tx, id, ct);
        await c.ExecuteAsync(new CommandDefinition(
            "DELETE FROM calendar_schedule_weeks WHERE id = @id", new { id }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return true;
    }

    private static Task InsertAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid weekId, PlannedAppointment a, CancellationToken ct)
        => c.ExecuteAsync(new CommandDefinition("""
            INSERT INTO calendar_schedule_appointments (week_id, day, sort, title, start_utc, end_utc, body_html, user_id)
            VALUES (@weekId, @day, @sort, @title, @start, @end, @body, @userId)
            """, new { weekId, day = a.Day, sort = a.Sort, title = a.Title, start = a.StartUtc, end = a.EndUtc, body = a.BodyHtml, userId = a.UserId },
            tx, cancellationToken: ct));
}
