using Dapper;
using Npgsql;

namespace Servicedesk.Infrastructure.Calendar.Schedules;

/// The Outlook sync rows of calendar schedules. The state writes (synced,
/// failed, cancelled, forgotten) are the shared <see cref="CalendarEventStore"/>
/// SQL; the retry loop is <see cref="CalendarSyncLoop"/>.
public interface IScheduleEventRepository : ICalendarRowStore
{
    Task<IReadOnlyList<ScheduleEventRow>> ListDueAsync(int maxAttempts, int limit, CancellationToken ct);
    /// Live (not cancelled) rows of a week's appointments, for the status column.
    Task<IReadOnlyList<ScheduleEventRow>> ListForWeekAsync(Guid weekId, CancellationToken ct);
    Task MarkSyncedAsync(Guid rowId, CalendarEventResult result, int version, CancellationToken ct);
    Task MarkCancelledAsync(Guid rowId, CancellationToken ct);
    /// Manual retry: the week's failed rows back in the queue.
    Task<int> RetryFailedAsync(Guid weekId, CancellationToken ct);
}

public sealed class ScheduleEventRepository : IScheduleEventRepository
{
    private readonly NpgsqlDataSource _ds;
    private readonly CalendarEventStore _store;

    public ScheduleEventRepository(NpgsqlDataSource ds)
    {
        _ds = ds;
        _store = new CalendarEventStore(ds, CalendarEventStore.ScheduleTable);
    }

    private const string RowSelect = """
        SELECT e.id AS Id, e.appointment_id AS AppointmentId, e.week_id AS WeekId, e.user_id AS UserId,
               e.status AS Status, e.graph_event_id AS GraphEventId, e.web_link AS WebLink,
               e.synced_version AS SyncedVersion, e.attempts AS Attempts, e.next_attempt_utc AS NextAttemptUtc,
               e.last_error AS LastError, e.updated_utc AS UpdatedUtc,
               u.email::text AS UserEmail, COALESCE(NULLIF(u.display_name, ''), u.email::text) AS UserName,
               u.calendar_id AS CalendarId,
               a.user_id AS ApptUserId, a.title AS Title, a.start_utc AS StartUtc, a.end_utc AS EndUtc,
               a.body_html AS BodyHtml, COALESCE(a.version, 0) AS ApptVersion, w.name AS WeekName
        FROM calendar_schedule_events e
        JOIN users u ON u.id = e.user_id
        LEFT JOIN calendar_schedule_appointments a ON a.id = e.appointment_id
        LEFT JOIN calendar_schedule_weeks w ON w.id = e.week_id
        """;

    public async Task<IReadOnlyList<ScheduleEventRow>> ListDueAsync(int maxAttempts, int limit, CancellationToken ct)
    {
        await using var c = await _ds.OpenConnectionAsync(ct);
        var rows = await c.QueryAsync<ScheduleEventRow>(new CommandDefinition(
            RowSelect + CalendarEventStore.DueWhere, new { maxAttempts, limit }, cancellationToken: ct));
        return rows.ToList();
    }

    public async Task<IReadOnlyList<ScheduleEventRow>> ListForWeekAsync(Guid weekId, CancellationToken ct)
    {
        await using var c = await _ds.OpenConnectionAsync(ct);
        var rows = await c.QueryAsync<ScheduleEventRow>(new CommandDefinition(
            RowSelect + " WHERE e.week_id = @weekId AND e.appointment_id IS NOT NULL AND e.status <> 'Cancelled' ORDER BY e.created_utc, e.id",
            new { weekId }, cancellationToken: ct));
        return rows.ToList();
    }

    public Task MarkSyncedAsync(Guid rowId, CalendarEventResult result, int version, CancellationToken ct)
        => _store.MarkSyncedAsync(rowId, result, version, string.Empty, ct);

    public Task MarkFailedAsync(Guid rowId, string error, DateTime? nextAttemptUtc, CancellationToken ct)
        => _store.MarkFailedAsync(rowId, error, nextAttemptUtc, ct);

    public Task MarkCancelledAsync(Guid rowId, CancellationToken ct) => _store.MarkCancelledAsync(rowId, ct);

    public Task ForgetEventAsync(Guid rowId, CancellationToken ct) => _store.ForgetEventAsync(rowId, ct);

    public async Task<int> RetryFailedAsync(Guid weekId, CancellationToken ct)
    {
        await using var c = await _ds.OpenConnectionAsync(ct);
        return await c.ExecuteAsync(new CommandDefinition("""
            UPDATE calendar_schedule_events
               SET status = CASE WHEN status = 'CancelPending' THEN 'CancelPending' ELSE 'Pending' END,
                   attempts = 0, next_attempt_utc = NULL, updated_utc = now()
             WHERE week_id = @weekId AND (status = 'Failed' OR (status = 'CancelPending' AND last_error <> ''))
            """, new { weekId }, cancellationToken: ct));
    }
}

/// The sync-row half of a week save, run inside the week's transaction.
/// Declarative: whatever the edit was, afterwards every appointment that has
/// an agent and has not ended has one live row for that agent, a row whose
/// content is behind is queued again, and a row whose appointment is gone or
/// moved to another agent is cancelled (dropped when it never reached Outlook).
internal static class ScheduleEventSql
{
    public static async Task ReconcileWeekAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid weekId, CancellationToken ct)
    {
        // 1. Rows that should no longer exist.
        const string unwanted = """
            e.week_id = @weekId AND e.status NOT IN ('Cancelled','CancelPending')
            AND NOT EXISTS (SELECT 1 FROM calendar_schedule_appointments a
                            WHERE a.id = e.appointment_id AND a.user_id = e.user_id)
            """;
        await c.ExecuteAsync(new CommandDefinition(
            "DELETE FROM calendar_schedule_events e WHERE e.graph_event_id IS NULL AND " + unwanted,
            new { weekId }, tx, cancellationToken: ct));
        await c.ExecuteAsync(new CommandDefinition("""
            UPDATE calendar_schedule_events e
               SET status = 'CancelPending', attempts = 0, next_attempt_utc = NULL, last_error = '', updated_utc = now()
             WHERE e.graph_event_id IS NOT NULL AND
            """ + " " + unwanted, new { weekId }, tx, cancellationToken: ct));

        // 2. One live row per assigned upcoming appointment (a cancelled or
        //    cancelling row for the same agent comes back to life).
        await c.ExecuteAsync(new CommandDefinition("""
            INSERT INTO calendar_schedule_events (appointment_id, week_id, user_id, status)
            SELECT a.id, a.week_id, a.user_id, 'Pending'
              FROM calendar_schedule_appointments a
             WHERE a.week_id = @weekId AND a.user_id IS NOT NULL AND a.end_utc > now()
            ON CONFLICT (appointment_id, user_id) WHERE appointment_id IS NOT NULL
            DO UPDATE SET status = 'Pending', attempts = 0, next_attempt_utc = NULL, last_error = '', updated_utc = now()
             WHERE calendar_schedule_events.status IN ('Cancelled','CancelPending')
            """, new { weekId }, tx, cancellationToken: ct));

        // 3. Content behind the appointment: write it again.
        await c.ExecuteAsync(new CommandDefinition("""
            UPDATE calendar_schedule_events e
               SET status = 'Pending', attempts = 0, next_attempt_utc = NULL, last_error = '', updated_utc = now()
              FROM calendar_schedule_appointments a
             WHERE e.appointment_id = a.id AND a.week_id = @weekId AND e.user_id = a.user_id
               AND e.status IN ('Synced','Failed') AND e.synced_version <> a.version AND a.end_utc > now()
            """, new { weekId }, tx, cancellationToken: ct));
    }

    /// Before a week is deleted: its upcoming events are cancelled (dropped
    /// when never written); events of appointments that already ended stay.
    public static async Task CancelUpcomingAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid weekId, CancellationToken ct)
    {
        const string upcoming = """
            e.week_id = @weekId AND e.status NOT IN ('Cancelled','CancelPending')
            AND EXISTS (SELECT 1 FROM calendar_schedule_appointments a WHERE a.id = e.appointment_id AND a.end_utc > now())
            """;
        await c.ExecuteAsync(new CommandDefinition(
            "DELETE FROM calendar_schedule_events e WHERE e.graph_event_id IS NULL AND " + upcoming,
            new { weekId }, tx, cancellationToken: ct));
        await c.ExecuteAsync(new CommandDefinition("""
            UPDATE calendar_schedule_events e
               SET status = 'CancelPending', attempts = 0, next_attempt_utc = NULL, last_error = '', updated_utc = now()
             WHERE e.graph_event_id IS NOT NULL AND
            """ + " " + upcoming, new { weekId }, tx, cancellationToken: ct));
    }
}
