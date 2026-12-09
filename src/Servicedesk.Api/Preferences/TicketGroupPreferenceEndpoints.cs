using Microsoft.AspNetCore.Mvc;
using Servicedesk.Api.Auth;
using Servicedesk.Infrastructure.Access;
using Servicedesk.Infrastructure.Preferences;

namespace Servicedesk.Api.Preferences;

/// Profile → Ticket list groups: which group bars start collapsed, per view,
/// and the red dot on a collapsed group holding New/Open tickets. Only the
/// caller's own row; saving a view's choices needs access to that view.
public static class TicketGroupPreferenceEndpoints
{
    public static IEndpointRouteBuilder MapTicketGroupPreferenceEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/preferences/ticket-groups")
            .WithTags("Preferences")
            .RequireAuthorization(AuthorizationPolicies.RequireAgent);

        group.MapGet("/", async (
            HttpContext http, [FromServices] IUserPreferenceStore prefs, CancellationToken ct) =>
        {
            var raw = await prefs.GetAsync(ActorContext.GetUserId(http), TicketGroupPreferences.PreferenceKey, ct);
            return Results.Ok(TicketGroupPreferences.Parse(raw));
        }).WithName("GetTicketGroupPreferences");

        group.MapPut("/", async (
            [FromBody] TicketGroupPreference? req,
            HttpContext http, [FromServices] IUserPreferenceStore prefs,
            [FromServices] IViewAccessService viewAccess, CancellationToken ct) =>
        {
            var clean = TicketGroupPreferences.Normalize(req);
            if (clean is null)
                return Results.BadRequest(new { error = "Invalid ticket group preferences." });

            var userId = ActorContext.GetUserId(http);
            var role = ActorContext.GetRole(http.User);
            // Same answer for a missing and an inaccessible view (no enumeration).
            foreach (var viewId in TicketGroupPreferences.ViewIds(clean))
            {
                if (!await viewAccess.HasViewAccessAsync(userId, role, viewId, ct))
                    return Results.BadRequest(new { error = "Unknown view." });
            }

            await prefs.SetAsync(userId, TicketGroupPreferences.PreferenceKey, TicketGroupPreferences.Serialize(clean), ct);
            return Results.Ok(clean);
        }).WithName("UpdateTicketGroupPreferences");

        return app;
    }
}
