using Dapper;
using Npgsql;

namespace Servicedesk.Infrastructure.Calendar.Schedules;

public enum ScheduleWriteOutcome { Saved, NotFound, Conflict }

public interface IScheduleTemplateRepository
{
    Task<IReadOnlyList<ScheduleTemplateRow>> ListAsync(bool includeArchived, CancellationToken ct);
    Task<(ScheduleTemplateRow Template, IReadOnlyList<ScheduleSlotRow> Slots)?> GetAsync(Guid id, CancellationToken ct);
    Task<Guid> CreateAsync(ScheduleTemplateInput input, Guid userId, CancellationToken ct);
    /// Replaces name, days and every slot when <paramref name="expectedVersion"/>
    /// is still current (shared editing: a stale save is a Conflict).
    Task<ScheduleWriteOutcome> UpdateAsync(Guid id, int expectedVersion, ScheduleTemplateInput input, Guid userId, CancellationToken ct);
    Task<bool> SetArchivedAsync(Guid id, bool archived, Guid userId, CancellationToken ct);
}

public sealed class ScheduleTemplateRepository : IScheduleTemplateRepository
{
    private readonly NpgsqlDataSource _ds;

    public ScheduleTemplateRepository(NpgsqlDataSource ds) => _ds = ds;

    private const string TemplateSelect = """
        SELECT t.id AS Id, t.name AS Name, t.description AS Description, t.weekdays AS Weekdays,
               t.is_archived AS IsArchived, t.version AS Version, t.updated_utc AS UpdatedUtc,
               COALESCE(NULLIF(u.display_name, ''), u.email::text) AS UpdatedByName,
               (SELECT COUNT(*)::int FROM calendar_schedule_template_slots s WHERE s.template_id = t.id) AS SlotCount
        FROM calendar_schedule_templates t
        LEFT JOIN users u ON u.id = t.updated_by_user_id
        """;

    public async Task<IReadOnlyList<ScheduleTemplateRow>> ListAsync(bool includeArchived, CancellationToken ct)
    {
        await using var c = await _ds.OpenConnectionAsync(ct);
        var rows = await c.QueryAsync<ScheduleTemplateRow>(new CommandDefinition(
            TemplateSelect + " WHERE (@includeArchived OR NOT t.is_archived) ORDER BY t.is_archived, lower(t.name), t.id",
            new { includeArchived }, cancellationToken: ct));
        return rows.ToList();
    }

    public async Task<(ScheduleTemplateRow Template, IReadOnlyList<ScheduleSlotRow> Slots)?> GetAsync(Guid id, CancellationToken ct)
    {
        await using var c = await _ds.OpenConnectionAsync(ct);
        var t = await c.QuerySingleOrDefaultAsync<ScheduleTemplateRow>(new CommandDefinition(
            TemplateSelect + " WHERE t.id = @id", new { id }, cancellationToken: ct));
        if (t is null) return null;
        var slots = await c.QueryAsync<ScheduleSlotRow>(new CommandDefinition("""
            SELECT s.id AS Id, s.template_id AS TemplateId, s.sort AS Sort, s.title AS Title,
                   s.start_minute AS StartMinute, s.end_minute AS EndMinute, s.body_html AS BodyHtml,
                   s.default_user_id AS DefaultUserId,
                   COALESCE(NULLIF(u.display_name, ''), u.email::text) AS DefaultUserName
            FROM calendar_schedule_template_slots s
            LEFT JOIN users u ON u.id = s.default_user_id
            WHERE s.template_id = @id
            ORDER BY s.sort, s.start_minute, s.id
            """, new { id }, cancellationToken: ct));
        return (t, slots.ToList());
    }

    public async Task<Guid> CreateAsync(ScheduleTemplateInput input, Guid userId, CancellationToken ct)
    {
        await using var c = await _ds.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var id = await c.ExecuteScalarAsync<Guid>(new CommandDefinition("""
            INSERT INTO calendar_schedule_templates (name, description, weekdays, created_by_user_id, updated_by_user_id)
            VALUES (@name, @description, @weekdays, @userId, @userId)
            RETURNING id
            """, new { name = input.Name, description = input.Description, weekdays = input.Weekdays, userId }, tx, cancellationToken: ct));
        await InsertSlotsAsync(c, tx, id, input.Slots, ct);
        await tx.CommitAsync(ct);
        return id;
    }

    public async Task<ScheduleWriteOutcome> UpdateAsync(Guid id, int expectedVersion, ScheduleTemplateInput input, Guid userId, CancellationToken ct)
    {
        await using var c = await _ds.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var version = await c.ExecuteScalarAsync<int?>(new CommandDefinition(
            "SELECT version FROM calendar_schedule_templates WHERE id = @id FOR UPDATE", new { id }, tx, cancellationToken: ct));
        if (version is null) return ScheduleWriteOutcome.NotFound;
        if (version != expectedVersion) return ScheduleWriteOutcome.Conflict;

        await c.ExecuteAsync(new CommandDefinition("""
            UPDATE calendar_schedule_templates
               SET name = @name, description = @description, weekdays = @weekdays,
                   version = version + 1, updated_by_user_id = @userId, updated_utc = now()
             WHERE id = @id
            """, new { id, name = input.Name, description = input.Description, weekdays = input.Weekdays, userId }, tx, cancellationToken: ct));
        await c.ExecuteAsync(new CommandDefinition(
            "DELETE FROM calendar_schedule_template_slots WHERE template_id = @id", new { id }, tx, cancellationToken: ct));
        await InsertSlotsAsync(c, tx, id, input.Slots, ct);
        await tx.CommitAsync(ct);
        return ScheduleWriteOutcome.Saved;
    }

    public async Task<bool> SetArchivedAsync(Guid id, bool archived, Guid userId, CancellationToken ct)
    {
        await using var c = await _ds.OpenConnectionAsync(ct);
        return await c.ExecuteAsync(new CommandDefinition("""
            UPDATE calendar_schedule_templates
               SET is_archived = @archived, version = version + 1, updated_by_user_id = @userId, updated_utc = now()
             WHERE id = @id
            """, new { id, archived, userId }, cancellationToken: ct)) > 0;
    }

    private static async Task InsertSlotsAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid templateId,
        IReadOnlyList<ScheduleSlotInput> slots, CancellationToken ct)
    {
        for (var i = 0; i < slots.Count; i++)
        {
            var s = slots[i];
            await c.ExecuteAsync(new CommandDefinition("""
                INSERT INTO calendar_schedule_template_slots (template_id, sort, title, start_minute, end_minute, body_html, default_user_id)
                VALUES (@templateId, @sort, @title, @start, @end, @body, @userId)
                """, new { templateId, sort = i, title = s.Title, start = s.StartMinute, end = s.EndMinute, body = s.BodyHtml, userId = s.DefaultUserId },
                tx, cancellationToken: ct));
        }
    }
}
