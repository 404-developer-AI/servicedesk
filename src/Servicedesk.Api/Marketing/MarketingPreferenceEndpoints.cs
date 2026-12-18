using Microsoft.AspNetCore.Mvc;
using Servicedesk.Infrastructure.Audit;
using Servicedesk.Infrastructure.Marketing;
using Servicedesk.Infrastructure.Settings;

namespace Servicedesk.Api.Marketing;

public sealed record MarketingPreferenceRequest(bool UnsubscribeAll, Guid[]? UnsubscribedCategoryIds);

/// The public side of the unsubscribe link (<c>/mail-preferences/{token}</c>
/// in the SPA). No session: the 256-bit token is the only credential (looked
/// up by its SHA-256 hash); CSRF-exempt and rate-limited like the other
/// public token pages. The answer is a whitelist: the masked address, the
/// sender name and the mail categories. Opening the link never changes
/// anything, because mail scanners open every link; only a POST does.
public static class MarketingPreferenceEndpoints
{
    private const int MaxCategories = 200;

    public static IEndpointRouteBuilder MapMarketingPreferenceEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/marketing-preferences")
            .WithTags("MarketingPreferencesPublic")
            .RequireRateLimiting("intake-public");

        group.MapGet("/{token}", async (string token, IMarketingOptOutRepository optOuts, IMarketingAudienceRepository audience,
            ISettingsService settings, HttpContext http, CancellationToken ct) =>
        {
            if (await optOuts.GetByTokenAsync(token, ct) is not { } prefs) return Results.NotFound();
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await ViewAsync(prefs, audience, settings, ct));
        }).WithName("GetMarketingPreferences");

        group.MapPost("/{token}", async (string token, [FromBody] MarketingPreferenceRequest req, IMarketingOptOutRepository optOuts,
            IMarketingAudienceRepository audience, ISettingsService settings, IAuditLogger audit, HttpContext http, CancellationToken ct) =>
        {
            var ids = req.UnsubscribedCategoryIds ?? [];
            if (ids.Length > MaxCategories) return MarketingApi.BadRequest("Too many categories.");
            if (await optOuts.SaveByTokenAsync(token, req.UnsubscribeAll, ids, ct) is not { } changed) return Results.NotFound();
            if (await optOuts.GetByTokenAsync(token, ct) is not { } prefs) return Results.NotFound();
            if (changed)
                await AuditAsync(audit, http, prefs.Email, new { prefs.OptedOutOfAll, categories = prefs.OptedOutCategoryIds, oneClick = false }, ct);
            return Results.Ok(await ViewAsync(prefs, audience, settings, ct));
        }).WithName("SaveMarketingPreferences");

        // RFC 8058: the unsubscribe button of the mail program itself. The
        // form body (List-Unsubscribe=One-Click) carries nothing we need. An
        // unknown category still unsubscribes, from everything: whoever
        // pressed that button never ends up still subscribed.
        group.MapPost("/{token}/one-click", async (string token, [FromQuery] Guid? category, IMarketingOptOutRepository optOuts,
            IMarketingAudienceRepository audience, IAuditLogger audit, HttpContext http, CancellationToken ct) =>
        {
            if (await optOuts.GetByTokenAsync(token, ct) is not { } prefs) return Results.NotFound();
            var known = category is { } id && (await audience.ListCategoriesAsync(ct))
                .Any(c => c.Id == id && c.Kind == MarketingCategoryKinds.Marketing);
            var target = known ? category : null;
            if (await optOuts.AddOptOutAsync(prefs.Email, target, MarketingOptOutSources.Recipient, null, ct))
                await AuditAsync(audit, http, prefs.Email, new { category = target, oneClick = true }, ct);
            return Results.Ok(new { status = "unsubscribed" });
        }).WithName("OneClickMarketingUnsubscribe");

        return app;
    }

    private static async Task<object> ViewAsync(MarketingPreferences prefs, IMarketingAudienceRepository audience,
        ISettingsService settings, CancellationToken ct)
    {
        var categories = (await audience.ListCategoriesAsync(ct)).Where(c => c.IsActive).ToList();
        return new
        {
            email = MarketingEmail.Mask(prefs.Email),
            senderName = (await settings.GetOrAsync<string?>(SettingKeys.Marketing.SenderName, null, ct))?.Trim() ?? "",
            unsubscribedFromAll = prefs.OptedOutOfAll,
            categories = categories.Where(c => c.Kind == MarketingCategoryKinds.Marketing).Select(c => new
            {
                id = c.Id, name = c.Name, description = c.Description, unsubscribed = prefs.OptedOutCategoryIds.Contains(c.Id),
            }),
            serviceCategories = categories.Where(c => c.Kind == MarketingCategoryKinds.Service)
                .Select(c => new { name = c.Name, description = c.Description }),
        };
    }

    private static Task AuditAsync(IAuditLogger audit, HttpContext http, string email, object payload, CancellationToken ct)
        => audit.LogAsync(new AuditEvent(
            EventType: "marketing.preferences.changed",
            Actor: "recipient",
            ActorRole: "anon",
            Target: email,
            ClientIp: http.Connection.RemoteIpAddress?.ToString(),
            UserAgent: http.Request.Headers.UserAgent.ToString(),
            Payload: payload), ct);
}
