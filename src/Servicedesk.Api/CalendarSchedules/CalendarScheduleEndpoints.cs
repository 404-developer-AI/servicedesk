using Microsoft.AspNetCore.Mvc;
using Servicedesk.Api.Auth;
using Servicedesk.Infrastructure.Audit;
using Servicedesk.Infrastructure.Calendar;
using Servicedesk.Infrastructure.Calendar.Schedules;
using Servicedesk.Infrastructure.Settings;

namespace Servicedesk.Api.CalendarSchedules;

public sealed record ScheduleSlotRequest(string? Title, int StartMinute, int EndMinute, string? BodyHtml, Guid? DefaultUserId);

public sealed record ScheduleTemplateRequest(string? Name, string? Description, int Weekdays, IReadOnlyList<ScheduleSlotRequest>? Slots,
    int? Version);

public sealed record ScheduleArchiveRequest(bool Archived);

/// Calendar schedules — recurring weekly appointment templates planned into
/// the agents' Outlook calendars, not tied to a ticket. Every route sits
/// behind the Agent role and the per-user <c>calendar_schedules_enabled</c>
/// flag (the access boundary, admins included). Templates and weeks are
/// shared among flag holders; writes are audited.
/// - <c>/api/calendar-schedules/config</c>: limits + whether saving can write
///   to Outlook right now (agent projection, never the admin settings API).
/// - <c>/api/calendar-schedules/templates[/{id}[/archive]]</c>.
/// - <c>/api/calendar-schedules/weeks…</c>: see <see cref="CalendarScheduleWeekEndpoints"/>.
public static class CalendarScheduleEndpoints
{
    public static IEndpointRouteBuilder MapCalendarScheduleEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/calendar-schedules")
            .WithTags("CalendarSchedules")
            .RequireAuthorization(AuthorizationPolicies.RequireAgent)
            .RequireFeature(UserFeature.CalendarSchedules);

        group.MapGet("/config", async (HttpContext http, ISettingsService settings, CancellationToken ct) =>
        {
            var calendarEnabled = await CalendarSyncOptions.EnabledAsync(settings, ct);
            return Results.Ok(new
            {
                calendarEnabled,
                microsoftSignIn = CalendarSyncService.IsMicrosoftSignIn(Amr(http)),
                maxSlotsPerTemplate = Math.Clamp(await settings.GetOrAsync<int>(SettingKeys.Calendar.ScheduleMaxSlotsPerTemplate, 10, ct), 1, 30),
                maxAppointmentsPerDay = Math.Clamp(await settings.GetOrAsync<int>(SettingKeys.Calendar.ScheduleMaxAppointmentsPerDay, 15, ct), 1, 50),
            });
        }).WithName("GetCalendarScheduleConfig");

        group.MapGet("/templates", async ([FromQuery] bool? includeArchived, IScheduleTemplateRepository templates, CancellationToken ct) =>
            Results.Ok(new { items = (await templates.ListAsync(includeArchived ?? false, ct)).Select(MapTemplate) }))
            .WithName("ListCalendarScheduleTemplates");

        group.MapGet("/templates/{id:guid}", async (Guid id, IScheduleTemplateRepository templates, CancellationToken ct) =>
        {
            if (await templates.GetAsync(id, ct) is not { } t) return Results.NotFound();
            return Results.Ok(new
            {
                template = MapTemplate(t.Template),
                slots = t.Slots.Select(s => new
                {
                    s.Id, s.Title, s.StartMinute, s.EndMinute, s.BodyHtml, s.DefaultUserId, s.DefaultUserName,
                }),
            });
        }).WithName("GetCalendarScheduleTemplate");

        group.MapPost("/templates", async ([FromBody] ScheduleTemplateRequest req, HttpContext http, IScheduleService schedules,
            IAuditLogger audit, CancellationToken ct) =>
        {
            var outcome = await schedules.CreateTemplateAsync(ToInput(req), ActorContext.GetUserId(http), ct);
            if (outcome is ScheduleOutcome.Ok ok)
                await AuditAsync(audit, http, "calendar.schedule.template.created", ok.Id, new { name = req.Name, slots = req.Slots?.Count ?? 0 }, ct);
            return ToResult(outcome, created: true);
        }).WithName("CreateCalendarScheduleTemplate");

        group.MapPut("/templates/{id:guid}", async (Guid id, [FromBody] ScheduleTemplateRequest req, HttpContext http,
            IScheduleService schedules, IAuditLogger audit, CancellationToken ct) =>
        {
            if (req.Version is not { } version) return Results.BadRequest(new { error = "version is required." });
            var outcome = await schedules.UpdateTemplateAsync(id, version, ToInput(req), ActorContext.GetUserId(http), ct);
            if (outcome is ScheduleOutcome.Ok)
                await AuditAsync(audit, http, "calendar.schedule.template.updated", id, new { name = req.Name, slots = req.Slots?.Count ?? 0 }, ct);
            return ToResult(outcome);
        }).WithName("UpdateCalendarScheduleTemplate");

        group.MapPost("/templates/{id:guid}/archive", async (Guid id, [FromBody] ScheduleArchiveRequest req, HttpContext http,
            IScheduleTemplateRepository templates, IAuditLogger audit, CancellationToken ct) =>
        {
            if (!await templates.SetArchivedAsync(id, req.Archived, ActorContext.GetUserId(http), ct)) return Results.NotFound();
            await AuditAsync(audit, http, req.Archived ? "calendar.schedule.template.archived" : "calendar.schedule.template.restored", id, null, ct);
            return Results.NoContent();
        }).WithName("ArchiveCalendarScheduleTemplate");

        CalendarScheduleWeekEndpoints.Map(group);
        return app;
    }

    internal static string? Amr(HttpContext http) => http.User.FindFirst(SessionAuthenticationHandler.AmrClaimType)?.Value;

    private static ScheduleTemplateInput ToInput(ScheduleTemplateRequest req) => new(
        req.Name ?? string.Empty,
        req.Description ?? string.Empty,
        req.Weekdays,
        (req.Slots ?? Array.Empty<ScheduleSlotRequest>())
            .Select(s => new ScheduleSlotInput(s.Title ?? string.Empty, s.StartMinute, s.EndMinute, s.BodyHtml ?? string.Empty, s.DefaultUserId))
            .ToList());

    private static object MapTemplate(ScheduleTemplateRow t) => new
    {
        t.Id, t.Name, t.Description, t.Weekdays, t.IsArchived, t.Version, t.UpdatedUtc, t.UpdatedByName, t.SlotCount,
    };

    internal static IResult ToResult(ScheduleOutcome outcome, bool created = false) => outcome switch
    {
        ScheduleOutcome.Ok ok => created ? Results.Created($"/api/calendar-schedules/{ok.Id}", new { id = ok.Id }) : Results.Ok(new { id = ok.Id }),
        ScheduleOutcome.Invalid inv => Results.BadRequest(new { error = inv.Error }),
        ScheduleOutcome.Conflict => Results.Conflict(new { error = "Someone else saved this in the meantime. Reload to see their changes, then make yours again." }),
        ScheduleOutcome.Duplicate d => Results.Conflict(new { error = "This week is already planned with this template.", existingId = d.ExistingId }),
        _ => Results.NotFound(),
    };

    internal static Task AuditAsync(IAuditLogger audit, HttpContext http, string eventType, Guid target, object? payload, CancellationToken ct)
    {
        var (actor, role) = ActorContext.Resolve(http);
        return audit.LogAsync(new AuditEvent(
            EventType: eventType,
            Actor: actor,
            ActorRole: role,
            Target: target.ToString(),
            ClientIp: http.Connection.RemoteIpAddress?.ToString(),
            UserAgent: http.Request.Headers.UserAgent.ToString(),
            Payload: payload), ct);
    }
}
