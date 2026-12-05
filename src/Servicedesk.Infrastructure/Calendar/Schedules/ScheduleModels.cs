namespace Servicedesk.Infrastructure.Calendar.Schedules;

/// Calendar schedules: recurring weekly appointment templates (e.g. the
/// daily monitoring duty) planned into the agents' Outlook calendars, one
/// week at a time. Templates and planned weeks are shared by every holder of
/// the per-user <c>calendar_schedules_enabled</c> flag.
public static class ScheduleLimits
{
    public const int MaxNameLength = 200;
    public const int MaxDescriptionLength = 2000;
    public const int MaxTitleLength = 250;
    public const int MaxBodyLength = 20_000;
    /// Mon–Fri (bit 0 = Monday … bit 6 = Sunday).
    public const int WorkWeek = 0b0011111;
    public const int MinutesPerDay = 1440;
}

public sealed class ScheduleTemplateRow
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int Weekdays { get; set; }
    public bool IsArchived { get; set; }
    public int Version { get; set; }
    public DateTime UpdatedUtc { get; set; }
    public string? UpdatedByName { get; set; }
    public int SlotCount { get; set; }
}

public sealed class ScheduleSlotRow
{
    public Guid Id { get; set; }
    public Guid TemplateId { get; set; }
    public int Sort { get; set; }
    public string Title { get; set; } = string.Empty;
    public int StartMinute { get; set; }
    public int EndMinute { get; set; }
    public string BodyHtml { get; set; } = string.Empty;
    public Guid? DefaultUserId { get; set; }
    public string? DefaultUserName { get; set; }
}

public sealed record ScheduleSlotInput(string Title, int StartMinute, int EndMinute, string BodyHtml, Guid? DefaultUserId);

public sealed record ScheduleTemplateInput(string Name, string Description, int Weekdays, IReadOnlyList<ScheduleSlotInput> Slots);

public sealed class ScheduleWeekRow
{
    public Guid Id { get; set; }
    public Guid? TemplateId { get; set; }
    public string? TemplateName { get; set; }
    public DateOnly WeekStart { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Version { get; set; }
    public DateTime UpdatedUtc { get; set; }
    public string? UpdatedByName { get; set; }
    public int AppointmentCount { get; set; }
    public int UnassignedCount { get; set; }
    /// Sync rows with work left (Pending / CancelPending) and failed ones.
    public int PendingCount { get; set; }
    public int FailedCount { get; set; }
}

public sealed class ScheduleAppointmentRow
{
    public Guid Id { get; set; }
    public Guid WeekId { get; set; }
    public DateOnly Day { get; set; }
    public int Sort { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    public string BodyHtml { get; set; } = string.Empty;
    public Guid? UserId { get; set; }
    public string? UserName { get; set; }
    public int Version { get; set; }
}

/// One appointment of a week as the client sends it: local wall-clock
/// minutes on a day (server zone), converted to UTC by the service.
/// <see cref="Id"/> = an existing appointment of this week, null = new.
public sealed record ScheduleAppointmentInput(Guid? Id, DateOnly Day, string Title, int StartMinute, int EndMinute,
    string BodyHtml, Guid? UserId);

/// A validated appointment, times in UTC, body sanitised.
public sealed record PlannedAppointment(Guid? Id, DateOnly Day, int Sort, string Title, DateTime StartUtc, DateTime EndUtc,
    string BodyHtml, Guid? UserId);

/// One Outlook sync row of a schedule appointment (see
/// <see cref="ICalendarSyncRow"/> for the shared status machine), with the
/// appointment it writes joined in. A row whose appointment is gone or now
/// belongs to someone else is cancelled.
public sealed class ScheduleEventRow : ICalendarSyncRow
{
    public Guid Id { get; set; }
    public Guid? AppointmentId { get; set; }
    public Guid? WeekId { get; set; }
    public Guid UserId { get; set; }
    public string Status { get; set; } = CalendarEventStatus.Pending;
    public string? GraphEventId { get; set; }
    public string? WebLink { get; set; }
    public int SyncedVersion { get; set; }
    public int Attempts { get; set; }
    public DateTime? NextAttemptUtc { get; set; }
    public string LastError { get; set; } = string.Empty;
    public DateTime UpdatedUtc { get; set; }
    public string UserEmail { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string? CalendarId { get; set; }
    // The appointment (null when it was removed).
    public Guid? ApptUserId { get; set; }
    public string? Title { get; set; }
    public DateTime? StartUtc { get; set; }
    public DateTime? EndUtc { get; set; }
    public string? BodyHtml { get; set; }
    public int ApptVersion { get; set; }
    public string? WeekName { get; set; }
}
