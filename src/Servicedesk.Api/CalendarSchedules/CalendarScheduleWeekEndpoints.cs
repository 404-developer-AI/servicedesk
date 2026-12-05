using Microsoft.AspNetCore.Mvc;
using Servicedesk.Api.Auth;
using Servicedesk.Infrastructure.Audit;
using Servicedesk.Infrastructure.Calendar;
using Servicedesk.Infrastructure.Calendar.Schedules;
using Servicedesk.Infrastructure.Settings;

namespace Servicedesk.Api.CalendarSchedules;

public sealed record ScheduleAppointmentRequest(Guid? Id, DateOnly Day, string? Title, int StartMinute, int EndMinute,
    string? BodyHtml, Guid? UserId);

public sealed record ScheduleWeekRequest(Guid? TemplateId, DateOnly? WeekStart, string? Name,
    IReadOnlyList<ScheduleAppointmentRequest>? Appointments, int? Version);

/// The planned weeks of Calendar schedules (group + gates from
/// <see cref="CalendarScheduleEndpoints"/>). Writes that reach Outlook need a
/// Microsoft 365 sign-in while calendar planning is on — the same rule as
/// planning from forms; with planning off a week saves and its appointments
/// wait until it is switched on.
public static class CalendarScheduleWeekEndpoints
{
    /// How far the week list reaches by default (and at most).
    private const int DefaultWeeksBack = 8, DefaultWeeksAhead = 26, MaxRangeDays = 2 * 366;

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/weeks", async ([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, IScheduleWeekRepository weeks,
            IScheduleService schedules, CancellationToken ct) =>
        {
            var today = await schedules.TodayAsync(ct);
            var f = from ?? ScheduleTime.WeekStart(today).AddDays(-7 * DefaultWeeksBack);
            var t = to ?? ScheduleTime.WeekStart(today).AddDays(7 * DefaultWeeksAhead);
            if (t < f || t.DayNumber - f.DayNumber > MaxRangeDays) return Results.BadRequest(new { error = "Pick a range of at most two years." });
            return Results.Ok(new { today, items = (await weeks.ListAsync(f, t, ct)).Select(MapWeek) });
        }).WithName("ListCalendarScheduleWeeks");

        group.MapGet("/weeks/draft", async ([FromQuery] Guid templateId, [FromQuery] DateOnly weekStart,
            IScheduleService schedules, IScheduleTemplateRepository templates, CancellationToken ct) =>
        {
            if (!ScheduleTime.IsMonday(weekStart)) return Results.BadRequest(new { error = "A week starts on a Monday." });
            if (await templates.GetAsync(templateId, ct) is not { } t) return Results.NotFound();
            var draft = await schedules.DraftAsync(templateId, weekStart, ct) ?? Array.Empty<ScheduleAppointmentView>();
            return Results.Ok(new { templateId, templateName = t.Template.Name, weekStart, name = t.Template.Name, appointments = draft });
        }).WithName("GetCalendarScheduleWeekDraft");

        group.MapGet("/weeks/{id:guid}", async (Guid id, IScheduleWeekRepository weeks, IScheduleEventRepository events,
            IScheduleService schedules, CancellationToken ct) =>
        {
            if (await weeks.GetAsync(id, ct) is not { } week) return Results.NotFound();
            var appointments = await schedules.ViewAsync(await weeks.ListAppointmentsAsync(id, ct), ct);
            var sync = (await events.ListForWeekAsync(id, ct)).ToLookup(e => e.AppointmentId);
            return Results.Ok(new
            {
                week = MapWeek(week),
                appointments = appointments.Select(a => new
                {
                    a.Id, a.Day, a.Sort, a.Title, a.StartUtc, a.EndUtc, a.StartMinute, a.EndMinute, a.BodyHtml,
                    a.UserId, a.UserName, a.Ended,
                    // The row for the current agent (a cancelling row for a
                    // previous agent is not this appointment's status).
                    sync = sync[a.Id].Where(e => e.UserId == a.UserId).Select(e => new
                    {
                        e.Status, e.LastError, e.WebLink, e.NextAttemptUtc, e.Attempts, e.UpdatedUtc,
                    }).FirstOrDefault(),
                }),
            });
        }).WithName("GetCalendarScheduleWeek");

        group.MapPost("/weeks", async ([FromBody] ScheduleWeekRequest req, HttpContext http, IScheduleService schedules,
            ISettingsService settings, IAuditLogger audit, CancellationToken ct) =>
        {
            if (await SignInErrorAsync(http, settings, ct) is { } denied) return denied;
            if (req.TemplateId is not { } templateId || req.WeekStart is not { } weekStart)
                return Results.BadRequest(new { error = "templateId and weekStart are required." });
            var outcome = await schedules.CreateWeekAsync(templateId, weekStart, req.Name, ToInput(req), ActorContext.GetUserId(http), ct);
            if (outcome is ScheduleOutcome.Ok ok)
                await CalendarScheduleEndpoints.AuditAsync(audit, http, "calendar.schedule.week.created", ok.Id,
                    new { templateId, weekStart, appointments = req.Appointments?.Count ?? 0 }, ct);
            return CalendarScheduleEndpoints.ToResult(outcome, created: true);
        }).WithName("CreateCalendarScheduleWeek");

        group.MapPut("/weeks/{id:guid}", async (Guid id, [FromBody] ScheduleWeekRequest req, HttpContext http,
            IScheduleService schedules, ISettingsService settings, IAuditLogger audit, CancellationToken ct) =>
        {
            if (await SignInErrorAsync(http, settings, ct) is { } denied) return denied;
            if (req.Version is not { } version) return Results.BadRequest(new { error = "version is required." });
            var outcome = await schedules.SaveWeekAsync(id, version, req.Name ?? string.Empty, ToInput(req), ActorContext.GetUserId(http), ct);
            if (outcome is ScheduleOutcome.Ok)
                await CalendarScheduleEndpoints.AuditAsync(audit, http, "calendar.schedule.week.updated", id,
                    new { appointments = req.Appointments?.Count ?? 0 }, ct);
            return CalendarScheduleEndpoints.ToResult(outcome);
        }).WithName("UpdateCalendarScheduleWeek");

        group.MapDelete("/weeks/{id:guid}", async (Guid id, HttpContext http, IScheduleWeekRepository weeks,
            ISettingsService settings, CalendarSyncSignal signal, IAuditLogger audit, CancellationToken ct) =>
        {
            if (await SignInErrorAsync(http, settings, ct) is { } denied) return denied;
            if (!await weeks.DeleteAsync(id, ct)) return Results.NotFound();
            signal.Wake();
            await CalendarScheduleEndpoints.AuditAsync(audit, http, "calendar.schedule.week.deleted", id, null, ct);
            return Results.NoContent();
        }).WithName("DeleteCalendarScheduleWeek");

        group.MapPost("/weeks/{id:guid}/retry", async (Guid id, HttpContext http, IScheduleWeekRepository weeks,
            IScheduleEventRepository events, ISettingsService settings, CalendarSyncSignal signal, CancellationToken ct) =>
        {
            if (await SignInErrorAsync(http, settings, ct) is { } denied) return denied;
            if (await weeks.GetAsync(id, ct) is null) return Results.NotFound();
            var n = await events.RetryFailedAsync(id, ct);
            if (n > 0) signal.Wake();
            return Results.Ok(new { retried = n });
        }).WithName("RetryCalendarScheduleWeek");
    }

    /// While planning in Outlook is on, a write needs a Microsoft 365 sign-in.
    private static async Task<IResult?> SignInErrorAsync(HttpContext http, ISettingsService settings, CancellationToken ct)
    {
        if (!await CalendarSyncOptions.EnabledAsync(settings, ct)) return null;
        if (CalendarSyncService.IsMicrosoftSignIn(CalendarScheduleEndpoints.Amr(http))) return null;
        return Results.Json(new { error = "Planning in Outlook needs a Microsoft 365 sign-in. Sign out and sign in with Microsoft to save this week." },
            statusCode: StatusCodes.Status403Forbidden);
    }

    private static IReadOnlyList<ScheduleAppointmentInput> ToInput(ScheduleWeekRequest req) =>
        (req.Appointments ?? Array.Empty<ScheduleAppointmentRequest>())
            .Select(a => new ScheduleAppointmentInput(a.Id, a.Day, a.Title ?? string.Empty, a.StartMinute, a.EndMinute,
                a.BodyHtml ?? string.Empty, a.UserId))
            .ToList();

    private static object MapWeek(ScheduleWeekRow w) => new
    {
        w.Id, w.TemplateId, w.TemplateName, w.WeekStart, w.Name, w.Version, w.UpdatedUtc, w.UpdatedByName,
        w.AppointmentCount, w.UnassignedCount, w.PendingCount, w.FailedCount,
    };
}
