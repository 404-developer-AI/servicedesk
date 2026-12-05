using Microsoft.Extensions.Logging;
using Servicedesk.Infrastructure.Audit;
using Servicedesk.Infrastructure.Settings;

namespace Servicedesk.Infrastructure.Calendar.Schedules;

public interface IScheduleSyncService
{
    /// One worker pass over the due schedule rows. Returns rows processed.
    Task<int> ProcessDueAsync(CancellationToken ct);
}

/// Writes calendar-schedule appointments to Outlook through the same Graph
/// client, settings and retry loop as form appointments — never a second
/// Graph path. A plain appointment in the agent's own calendar (no organizer,
/// no attendees, no Teams); the body is the appointment's description.
public sealed class ScheduleSyncService : IScheduleSyncService
{
    private const string CancelComment = "This appointment was cancelled in the servicedesk.";

    private readonly IScheduleEventRepository _repo;
    private readonly IGraphCalendarClient _graph;
    private readonly ISettingsService _settings;
    private readonly IAuditLogger _audit;
    private readonly ILogger<ScheduleSyncService> _logger;

    public ScheduleSyncService(IScheduleEventRepository repo, IGraphCalendarClient graph, ISettingsService settings,
        IAuditLogger audit, ILogger<ScheduleSyncService> logger)
    {
        _repo = repo;
        _graph = graph;
        _settings = settings;
        _audit = audit;
        _logger = logger;
    }

    public async Task<int> ProcessDueAsync(CancellationToken ct)
    {
        var options = await CalendarSyncOptions.LoadAsync(_settings, ct);
        if (!options.Enabled) return 0;
        var due = await _repo.ListDueAsync(options.MaxAttempts, CalendarSyncLoop.BatchSize, ct);
        await CalendarSyncLoop.RunAsync(due, _repo, (row, c) => ProcessRowAsync(row, options, c), null, _logger, ct);
        return due.Count;
    }

    private async Task ProcessRowAsync(ScheduleEventRow row, CalendarSyncOptions options, CancellationToken ct)
    {
        // Cancelled, or the appointment is gone / belongs to someone else now.
        var stale = row.AppointmentId is null || row.ApptUserId != row.UserId || row.StartUtc is null || row.EndUtc is null;
        if (row.Status == CalendarEventStatus.CancelPending || stale)
        {
            if (row.GraphEventId is not null)
                await _graph.CancelEventAsync(row.UserEmail, row.GraphEventId, false, CancelComment, ct);
            await _repo.MarkCancelledAsync(row.Id, ct);
            if (row.GraphEventId is not null) await AuditAsync("calendar.schedule.event.cancelled", row, ct);
            return;
        }

        var spec = BuildSpec(row, options);
        var result = row.GraphEventId is null
            ? await _graph.CreateEventAsync(row.UserEmail, row.CalendarId, spec, ct)
            : await _graph.UpdateEventAsync(row.UserEmail, row.GraphEventId, spec, ct);
        await _repo.MarkSyncedAsync(row.Id, result, row.ApptVersion, ct);
        await AuditAsync(row.GraphEventId is null ? "calendar.schedule.event.created" : "calendar.schedule.event.updated", row, ct);
    }

    public static CalendarEventSpec BuildSpec(ScheduleEventRow row, CalendarSyncOptions options) => new(
        Subject: row.Title ?? string.Empty,
        BodyHtml: row.BodyHtml ?? string.Empty,
        StartUtc: DateTime.SpecifyKind(row.StartUtc!.Value, DateTimeKind.Utc),
        EndUtc: DateTime.SpecifyKind(row.EndUtc!.Value, DateTimeKind.Utc),
        Location: string.Empty,
        IsTeams: false,
        Attendees: Array.Empty<CalendarAttendee>(),
        ShowAs: options.ShowAs,
        ReminderMinutes: options.ReminderMinutes,
        Category: options.Category,
        TransactionId: row.Id.ToString("N"));

    private Task AuditAsync(string eventType, ScheduleEventRow row, CancellationToken ct)
        => _audit.LogAsync(new AuditEvent(
            EventType: eventType,
            Actor: "system",
            ActorRole: "System",
            Target: (row.WeekId ?? row.Id).ToString(),
            ClientIp: null,
            UserAgent: null,
            Payload: new { calendarRow = row.Id, appointmentId = row.AppointmentId, mailbox = row.UserEmail }), ct);
}
