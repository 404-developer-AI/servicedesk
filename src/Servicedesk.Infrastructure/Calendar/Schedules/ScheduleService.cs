using Servicedesk.Infrastructure.Health;
using Servicedesk.Infrastructure.Settings;
using Servicedesk.Infrastructure.Tickets;

namespace Servicedesk.Infrastructure.Calendar.Schedules;

/// The outcome of a schedule write, mapped to HTTP by the endpoints.
public abstract record ScheduleOutcome
{
    public sealed record Ok(Guid Id) : ScheduleOutcome;
    public sealed record Invalid(string Error) : ScheduleOutcome;
    public sealed record NotFound : ScheduleOutcome;
    public sealed record Conflict : ScheduleOutcome;
    public sealed record Duplicate(Guid ExistingId) : ScheduleOutcome;
}

/// One appointment of a week as the page shows it: UTC plus the local day
/// and minutes in the server zone, so the client never converts zones.
public sealed record ScheduleAppointmentView(Guid? Id, DateOnly Day, int Sort, string Title, DateTime StartUtc, DateTime EndUtc,
    int StartMinute, int EndMinute, string BodyHtml, Guid? UserId, string? UserName, bool Ended);

public interface IScheduleService
{
    /// Today in the server zone (App.TimeZone) — never the client's clock.
    Task<DateOnly> TodayAsync(CancellationToken ct);
    Task<ScheduleOutcome> CreateTemplateAsync(ScheduleTemplateInput input, Guid userId, CancellationToken ct);
    Task<ScheduleOutcome> UpdateTemplateAsync(Guid id, int version, ScheduleTemplateInput input, Guid userId, CancellationToken ct);
    /// The template laid over one week, for the "Plan week" grid. Null when
    /// the template does not exist.
    Task<IReadOnlyList<ScheduleAppointmentView>?> DraftAsync(Guid templateId, DateOnly weekStart, CancellationToken ct);
    Task<IReadOnlyList<ScheduleAppointmentView>> ViewAsync(IReadOnlyList<ScheduleAppointmentRow> rows, CancellationToken ct);
    Task<ScheduleOutcome> CreateWeekAsync(Guid templateId, DateOnly weekStart, string? name,
        IReadOnlyList<ScheduleAppointmentInput> appointments, Guid userId, CancellationToken ct);
    Task<ScheduleOutcome> SaveWeekAsync(Guid id, int version, string name,
        IReadOnlyList<ScheduleAppointmentInput> appointments, Guid userId, CancellationToken ct);
}

public sealed class ScheduleService : IScheduleService
{
    private readonly IScheduleTemplateRepository _templates;
    private readonly IScheduleWeekRepository _weeks;
    private readonly ICalendarSyncRepository _users;
    private readonly ISettingsService _settings;
    private readonly ITicketHtmlSanitizer _sanitizer;
    private readonly CalendarSyncSignal _signal;

    public ScheduleService(IScheduleTemplateRepository templates, IScheduleWeekRepository weeks, ICalendarSyncRepository users,
        ISettingsService settings, ITicketHtmlSanitizer sanitizer, CalendarSyncSignal signal)
    {
        _templates = templates;
        _weeks = weeks;
        _users = users;
        _settings = settings;
        _sanitizer = sanitizer;
        _signal = signal;
    }

    public async Task<ScheduleOutcome> CreateTemplateAsync(ScheduleTemplateInput input, Guid userId, CancellationToken ct)
    {
        var (clean, error) = await CleanTemplateAsync(input, ct);
        if (clean is null) return new ScheduleOutcome.Invalid(error!);
        return new ScheduleOutcome.Ok(await _templates.CreateAsync(clean, userId, ct));
    }

    public async Task<ScheduleOutcome> UpdateTemplateAsync(Guid id, int version, ScheduleTemplateInput input, Guid userId, CancellationToken ct)
    {
        var (clean, error) = await CleanTemplateAsync(input, ct);
        if (clean is null) return new ScheduleOutcome.Invalid(error!);
        return await _templates.UpdateAsync(id, version, clean, userId, ct) switch
        {
            ScheduleWriteOutcome.Saved => new ScheduleOutcome.Ok(id),
            ScheduleWriteOutcome.Conflict => new ScheduleOutcome.Conflict(),
            _ => new ScheduleOutcome.NotFound(),
        };
    }

    public async Task<IReadOnlyList<ScheduleAppointmentView>?> DraftAsync(Guid templateId, DateOnly weekStart, CancellationToken ct)
    {
        if (await _templates.GetAsync(templateId, ct) is not { } t) return null;
        var tz = await ZoneAsync(ct);
        var now = DateTime.UtcNow;
        var users = await _users.GetUsersAsync(t.Slots.Where(s => s.DefaultUserId is not null).Select(s => s.DefaultUserId!.Value).Distinct().ToList(), ct);
        var list = new List<ScheduleAppointmentView>();
        foreach (var day in ScheduleTime.Days(ScheduleTime.WeekStart(weekStart), t.Template.Weekdays))
        {
            var sort = 0;
            foreach (var s in t.Slots)
            {
                var start = ScheduleTime.ToUtc(day, s.StartMinute, tz);
                var end = ScheduleTime.ToUtc(day, s.EndMinute, tz);
                // A default agent who is no longer active is left empty.
                var user = s.DefaultUserId is { } uid && users.TryGetValue(uid, out var u) && u.IsActive ? u : null;
                list.Add(new ScheduleAppointmentView(null, day, sort++, s.Title, start, end, s.StartMinute, s.EndMinute,
                    s.BodyHtml, user?.Id, user?.Name, end <= now));
            }
        }
        return list;
    }

    public async Task<IReadOnlyList<ScheduleAppointmentView>> ViewAsync(IReadOnlyList<ScheduleAppointmentRow> rows, CancellationToken ct)
    {
        var tz = await ZoneAsync(ct);
        var now = DateTime.UtcNow;
        return rows.Select(r => new ScheduleAppointmentView(r.Id, r.Day, r.Sort, r.Title, r.StartUtc, r.EndUtc,
            ScheduleTime.LocalMinute(r.StartUtc, r.Day, tz), ScheduleTime.LocalMinute(r.EndUtc, r.Day, tz),
            r.BodyHtml, r.UserId, r.UserName, r.EndUtc <= now)).ToList();
    }

    public async Task<ScheduleOutcome> CreateWeekAsync(Guid templateId, DateOnly weekStart, string? name,
        IReadOnlyList<ScheduleAppointmentInput> appointments, Guid userId, CancellationToken ct)
    {
        if (!ScheduleTime.IsMonday(weekStart)) return new ScheduleOutcome.Invalid("A week starts on a Monday.");
        if (await _templates.GetAsync(templateId, ct) is not { } t) return new ScheduleOutcome.NotFound();
        if (t.Template.IsArchived) return new ScheduleOutcome.Invalid("This template is archived. Restore it to plan a week with it.");
        var cleanName = CleanName(string.IsNullOrWhiteSpace(name) ? t.Template.Name : name);
        if (cleanName is null) return new ScheduleOutcome.Invalid($"Name must be 1 to {ScheduleLimits.MaxNameLength} characters.");

        var (planned, error) = await PlanAsync(weekStart, appointments, ct);
        if (planned is null) return new ScheduleOutcome.Invalid(error!);
        var result = await _weeks.CreateAsync(templateId, weekStart, cleanName, planned, userId, ct);
        return Map(result);
    }

    public async Task<ScheduleOutcome> SaveWeekAsync(Guid id, int version, string name,
        IReadOnlyList<ScheduleAppointmentInput> appointments, Guid userId, CancellationToken ct)
    {
        if (await _weeks.GetAsync(id, ct) is not { } week) return new ScheduleOutcome.NotFound();
        var cleanName = CleanName(name);
        if (cleanName is null) return new ScheduleOutcome.Invalid($"Name must be 1 to {ScheduleLimits.MaxNameLength} characters.");
        var (planned, error) = await PlanAsync(week.WeekStart, appointments, ct);
        if (planned is null) return new ScheduleOutcome.Invalid(error!);
        return Map(await _weeks.SaveAsync(id, version, cleanName, planned, userId, ct));
    }

    private ScheduleOutcome Map(ScheduleWeekSaveResult result)
    {
        switch (result)
        {
            case ScheduleWeekSaveResult.Saved s:
                _signal.Wake();
                return new ScheduleOutcome.Ok(s.Id);
            case ScheduleWeekSaveResult.Conflict: return new ScheduleOutcome.Conflict();
            case ScheduleWeekSaveResult.Duplicate d: return new ScheduleOutcome.Duplicate(d.ExistingId);
            case ScheduleWeekSaveResult.Rejected r: return new ScheduleOutcome.Invalid(r.Error);
            default: return new ScheduleOutcome.NotFound();
        }
    }

    private async Task<(IReadOnlyList<PlannedAppointment>? Planned, string? Error)> PlanAsync(
        DateOnly monday, IReadOnlyList<ScheduleAppointmentInput> input, CancellationToken ct)
    {
        var maxPerDay = Math.Clamp(await _settings.GetOrAsync<int>(SettingKeys.Calendar.ScheduleMaxAppointmentsPerDay, 15, ct), 1, 50);
        if (input.Count > maxPerDay * 7) return (null, $"At most {maxPerDay} appointments per day.");
        if (input.Where(a => a.Id is not null).GroupBy(a => a.Id).Any(g => g.Count() > 1))
            return (null, "An appointment appears twice. Reload the week and try again.");
        if (await UsersErrorAsync(input.Select(a => a.UserId), ct) is { } userError) return (null, userError);

        var tz = await ZoneAsync(ct);
        var planned = new List<PlannedAppointment>();
        foreach (var day in input.GroupBy(a => a.Day).OrderBy(g => g.Key))
        {
            if (day.Key < monday || day.Key > monday.AddDays(6)) return (null, "Every appointment must fall within the week.");
            if (day.Count() > maxPerDay) return (null, $"At most {maxPerDay} appointments on {day.Key:yyyy-MM-dd}.");
            var sort = 0;
            foreach (var a in day)
            {
                var title = (a.Title ?? string.Empty).Trim();
                if (title.Length is 0 or > ScheduleLimits.MaxTitleLength)
                    return (null, $"Every appointment needs a title of at most {ScheduleLimits.MaxTitleLength} characters.");
                if (!ScheduleTime.ValidMinutes(a.StartMinute, a.EndMinute))
                    return (null, $"\"{title}\" on {day.Key:yyyy-MM-dd}: the end must be after the start, on the same day.");
                if (CleanBody(a.BodyHtml) is not { } body)
                    return (null, $"The description of \"{title}\" is too long (at most {ScheduleLimits.MaxBodyLength} characters).");
                planned.Add(new PlannedAppointment(a.Id, day.Key, sort++, title,
                    ScheduleTime.ToUtc(day.Key, a.StartMinute, tz), ScheduleTime.ToUtc(day.Key, a.EndMinute, tz), body, a.UserId));
            }
        }
        return (planned, null);
    }

    private async Task<(ScheduleTemplateInput? Clean, string? Error)> CleanTemplateAsync(ScheduleTemplateInput input, CancellationToken ct)
    {
        var name = CleanName(input.Name);
        if (name is null) return (null, $"Name must be 1 to {ScheduleLimits.MaxNameLength} characters.");
        var description = (input.Description ?? string.Empty).Trim();
        if (description.Length > ScheduleLimits.MaxDescriptionLength)
            return (null, $"The description is at most {ScheduleLimits.MaxDescriptionLength} characters.");
        if (input.Weekdays is < 1 or > 127) return (null, "Pick at least one day of the week.");
        var maxSlots = Math.Clamp(await _settings.GetOrAsync<int>(SettingKeys.Calendar.ScheduleMaxSlotsPerTemplate, 10, ct), 1, 30);
        var slots = input.Slots ?? Array.Empty<ScheduleSlotInput>();
        if (slots.Count is 0) return (null, "Add at least one appointment.");
        if (slots.Count > maxSlots) return (null, $"A template holds at most {maxSlots} appointments per day.");
        if (await UsersErrorAsync(slots.Select(s => s.DefaultUserId), ct) is { } userError) return (null, userError);

        var clean = new List<ScheduleSlotInput>();
        foreach (var s in slots)
        {
            var title = (s.Title ?? string.Empty).Trim();
            if (title.Length is 0 or > ScheduleLimits.MaxTitleLength)
                return (null, $"Every appointment needs a title of at most {ScheduleLimits.MaxTitleLength} characters.");
            if (!ScheduleTime.ValidMinutes(s.StartMinute, s.EndMinute))
                return (null, $"\"{title}\": the end must be after the start, on the same day.");
            if (CleanBody(s.BodyHtml) is not { } body)
                return (null, $"The description of \"{title}\" is too long (at most {ScheduleLimits.MaxBodyLength} characters).");
            clean.Add(new ScheduleSlotInput(title, s.StartMinute, s.EndMinute, body, s.DefaultUserId));
        }
        return (new ScheduleTemplateInput(name, description, input.Weekdays, clean), null);
    }

    /// Every picked agent must be an active Agent or Admin.
    private async Task<string?> UsersErrorAsync(IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var wanted = ids.Where(i => i is not null).Select(i => i!.Value).Distinct().ToList();
        if (wanted.Count == 0) return null;
        var users = await _users.GetUsersAsync(wanted, ct);
        return wanted.All(id => users.TryGetValue(id, out var u) && u.IsActive)
            ? null
            : "Pick active agents only. Reload the page if someone was just deactivated.";
    }

    private static string? CleanName(string? name)
    {
        var n = (name ?? string.Empty).Trim();
        return n.Length is 0 or > ScheduleLimits.MaxNameLength ? null : n;
    }

    private string? CleanBody(string? html)
    {
        var raw = html ?? string.Empty;
        if (raw.Length > ScheduleLimits.MaxBodyLength) return null;
        return _sanitizer.Sanitize(raw) ?? string.Empty;
    }

    public async Task<DateOnly> TodayAsync(CancellationToken ct) => ScheduleTime.LocalDay(DateTime.UtcNow, await ZoneAsync(ct));

    private Task<TimeZoneInfo> ZoneAsync(CancellationToken ct) => HealthTimeFormat.ResolveDisplayZoneAsync(_settings, ct);
}
