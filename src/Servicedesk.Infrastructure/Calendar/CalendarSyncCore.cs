using Dapper;
using Microsoft.Extensions.Logging;
using Npgsql;
using Servicedesk.Infrastructure.Settings;

namespace Servicedesk.Infrastructure.Calendar;

/// The sync state every calendar source shares: form appointments
/// (<see cref="CalendarEventRow"/>) and calendar schedules
/// (<see cref="Schedules.ScheduleEventRow"/>). Same columns, same status
/// machine (<see cref="CalendarEventStatus"/>), same worker.
public interface ICalendarSyncRow
{
    Guid Id { get; }
    string Status { get; }
    string? GraphEventId { get; }
    int Attempts { get; }
}

/// The state writes the shared loop needs from a source's repository.
public interface ICalendarRowStore
{
    Task MarkFailedAsync(Guid rowId, string error, DateTime? nextAttemptUtc, CancellationToken ct);
    /// The Outlook event is gone (deleted there): forget its id so the next
    /// pass creates it again.
    Task ForgetEventAsync(Guid rowId, CancellationToken ct);
}

/// The calendar settings one worker pass reads once and every source uses.
public sealed record CalendarSyncOptions(bool Enabled, int MaxAttempts, string ShowAs, int ReminderMinutes, string Category)
{
    public static async Task<bool> EnabledAsync(ISettingsService settings, CancellationToken ct)
        => await settings.GetOrAsync<bool>(SettingKeys.Calendar.Enabled, false, ct);

    public static async Task<CalendarSyncOptions> LoadAsync(ISettingsService settings, CancellationToken ct) => new(
        await EnabledAsync(settings, ct),
        Math.Clamp(await settings.GetOrAsync<int>(SettingKeys.Calendar.MaxAttempts, 8, ct), 1, 20),
        (await settings.GetOrAsync<string>(SettingKeys.Calendar.ShowAs, "busy", ct)) ?? "busy",
        Math.Clamp(await settings.GetOrAsync<int>(SettingKeys.Calendar.ReminderMinutes, 15, ct), 0, 10080),
        (await settings.GetOrAsync<string>(SettingKeys.Calendar.Category, string.Empty, ct)) ?? string.Empty);
}

/// The one retry loop of the calendar sync, shared by every source: a Graph
/// failure never blocks anything, it marks the row Failed with a growing
/// pause (1, 2, 4 … minutes, capped at an hour) until Calendar.MaxAttempts,
/// then the row waits for a manual Retry. An event deleted in Outlook is
/// forgotten so the next pass creates it again.
public static class CalendarSyncLoop
{
    /// Rows per pass and per source; a full batch makes the worker go again.
    public const int BatchSize = 20;

    public static TimeSpan Backoff(int attempts) => TimeSpan.FromMinutes(Math.Min(60, Math.Pow(2, Math.Min(attempts, 6))));

    public static async Task RunAsync<TRow>(
        IReadOnlyList<TRow> due,
        ICalendarRowStore store,
        Func<TRow, CancellationToken, Task> process,
        Func<TRow, CancellationToken, Task>? afterFailure,
        ILogger logger,
        CancellationToken ct) where TRow : ICalendarSyncRow
    {
        foreach (var row in due)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await process(row, ct);
            }
            catch (CalendarSyncException ex)
            {
                if (ex.Gone && row.GraphEventId is not null && row.Status != CalendarEventStatus.CancelPending)
                {
                    // Deleted in Outlook: forget it; the next pass creates it again.
                    await store.ForgetEventAsync(row.Id, ct);
                    await store.MarkFailedAsync(row.Id, ex.Message, DateTime.UtcNow, ct);
                    continue;
                }
                await FailAsync(row, ex.Message);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Calendar sync failed for row {RowId}.", row.Id);
                await FailAsync(row, "Unexpected error while writing to Outlook.");
            }
        }

        async Task FailAsync(TRow row, string error)
        {
            await store.MarkFailedAsync(row.Id, error, DateTime.UtcNow + Backoff(row.Attempts), ct);
            if (afterFailure is not null)
            {
                try { await afterFailure(row, ct); } catch (Exception ex) when (ex is not OperationCanceledException) { /* cosmetic */ }
            }
        }
    }
}

/// The state writes on a calendar sync table. Both tables share these
/// columns, so the SQL lives once; the table name is one of the fixed
/// constants below, never input.
public sealed class CalendarEventStore
{
    public const string FormTable = "ticket_form_calendar_events";
    public const string ScheduleTable = "calendar_schedule_events";

    private readonly NpgsqlDataSource _ds;
    private readonly string _table;

    public CalendarEventStore(NpgsqlDataSource ds, string table)
    {
        if (table is not (FormTable or ScheduleTable)) throw new ArgumentOutOfRangeException(nameof(table));
        _ds = ds;
        _table = table;
    }

    public async Task MarkSyncedAsync(Guid rowId, CalendarEventResult result, int version, string attachmentsKey, CancellationToken ct)
    {
        await using var c = await _ds.OpenConnectionAsync(ct);
        await c.ExecuteAsync(new CommandDefinition($"""
            UPDATE {_table}
               SET status = 'Synced', recreate = FALSE, graph_event_id = @eventId,
                   ical_uid = COALESCE(@ical, ical_uid), web_link = COALESCE(@link, web_link), join_url = COALESCE(@join, join_url),
                   synced_version = @version, synced_attachments = @attachmentsKey,
                   attempts = 0, next_attempt_utc = NULL, last_error = '', updated_utc = now()
             WHERE id = @rowId
            """, new { rowId, eventId = result.Id, ical = result.ICalUId, link = result.WebLink, join = result.JoinUrl, version, attachmentsKey },
            cancellationToken: ct));
    }

    public async Task MarkFailedAsync(Guid rowId, string error, DateTime? nextAttemptUtc, CancellationToken ct)
    {
        await using var c = await _ds.OpenConnectionAsync(ct);
        await c.ExecuteAsync(new CommandDefinition($"""
            UPDATE {_table}
               SET status = CASE WHEN status = 'CancelPending' THEN 'CancelPending' ELSE 'Failed' END,
                   attempts = attempts + 1, next_attempt_utc = @next, last_error = @error, updated_utc = now()
             WHERE id = @rowId
            """, new { rowId, error = error.Length > 1000 ? error[..1000] : error, next = nextAttemptUtc }, cancellationToken: ct));
    }

    public async Task MarkCancelledAsync(Guid rowId, CancellationToken ct)
    {
        await using var c = await _ds.OpenConnectionAsync(ct);
        await c.ExecuteAsync(new CommandDefinition($"""
            UPDATE {_table}
               SET status = 'Cancelled', recreate = FALSE, graph_event_id = NULL, join_url = NULL,
                   attempts = 0, next_attempt_utc = NULL, last_error = '', updated_utc = now()
             WHERE id = @rowId
            """, new { rowId }, cancellationToken: ct));
    }

    public async Task ForgetEventAsync(Guid rowId, CancellationToken ct)
    {
        await using var c = await _ds.OpenConnectionAsync(ct);
        await c.ExecuteAsync(new CommandDefinition($"""
            UPDATE {_table}
               SET graph_event_id = NULL, recreate = FALSE, synced_attachments = '', updated_utc = now()
             WHERE id = @rowId
            """, new { rowId }, cancellationToken: ct));
    }

    /// The worker's queue condition, shared by both tables (alias e).
    public const string DueWhere = """
         WHERE e.status IN ('Pending','Failed','CancelPending')
           AND (e.status <> 'Failed' OR e.attempts < @maxAttempts)
           AND (e.next_attempt_utc IS NULL OR e.next_attempt_utc <= now())
         ORDER BY e.next_attempt_utc NULLS FIRST, e.updated_utc
         LIMIT @limit
        """;
}
