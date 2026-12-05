using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Servicedesk.Infrastructure.Audit;
using Servicedesk.Infrastructure.Auth;
using Servicedesk.Infrastructure.Auth.Sessions;
using Servicedesk.Infrastructure.Auth.Totp;
using Servicedesk.Infrastructure.Integrations.Adsolut;
using Servicedesk.Infrastructure.Secrets;
using Servicedesk.Infrastructure.Settings;

namespace Servicedesk.Api.Auth;

/// "My sessions" handlers (moved out of AuthEndpoints.cs, unchanged).
public static partial class AuthEndpoints
{
    // ---- My sessions -------------------------------------------------------

    private const int MaxUserAgentLength = 300;

    public sealed record MySessionDto(
        Guid PublicId,
        DateTime CreatedUtc,
        DateTime LastSeenUtc,
        DateTime ExpiresUtc,
        string? Ip,
        string? UserAgent,
        string Amr,
        bool Current);

    private static async Task<IResult> ListMySessions(
        HttpContext httpContext,
        ISessionService sessions,
        ISettingsService settings,
        CancellationToken ct)
    {
        var userId = ActorContext.TryGetUserId(httpContext);
        if (userId is null || !TryGetSessionId(httpContext, out var currentSessionId)) return Results.Unauthorized();

        var idleMinutes = await settings.GetAsync<int>(SettingKeys.Security.SessionIdleTimeoutMinutes, ct);
        var rows = await sessions.ListActiveForUserAsync(
            userId.Value, idleMinutes > 0 ? TimeSpan.FromMinutes(idleMinutes) : TimeSpan.Zero, ct);
        var items = rows.Select(r => new MySessionDto(
            r.PublicId,
            r.CreatedUtc,
            r.LastSeenUtc,
            r.ExpiresUtc,
            r.Ip,
            r.UserAgent is { Length: > MaxUserAgentLength } ua ? ua[..MaxUserAgentLength] : r.UserAgent,
            r.Amr,
            r.SessionId == currentSessionId)).ToList();
        return Results.Ok(new { items });
    }

    private static async Task<IResult> RevokeMySession(
        Guid publicId,
        HttpContext httpContext,
        ISessionService sessions,
        IAuditLogger audit,
        CancellationToken ct)
    {
        var userId = ActorContext.TryGetUserId(httpContext);
        if (userId is null || !TryGetSessionId(httpContext, out var currentSessionId)) return Results.Unauthorized();

        // Ending the session doing the request is a sign-out, which has its
        // own endpoint (it also clears the cookies). Refuse it here so this
        // endpoint only ever affects *other* devices.
        var own = await sessions.ListActiveForUserAsync(userId.Value, TimeSpan.Zero, ct);
        if (own.Any(r => r.PublicId == publicId && r.SessionId == currentSessionId))
        {
            return Results.BadRequest(new { error = "This is the current session. Use sign out instead." });
        }

        var revoked = await sessions.RevokeByPublicIdForUserAsync(userId.Value, publicId, ct);
        if (revoked is null) return Results.NotFound();

        await audit.LogAsync(new AuditEvent(
            EventType: AuthEventTypes.SessionRevoked,
            Actor: httpContext.User.FindFirst(ClaimTypes.Email)?.Value ?? "unknown",
            ActorRole: ActorContext.TryGetRole(httpContext.User) ?? "unknown",
            Target: userId.Value.ToString(),
            ClientIp: httpContext.Connection.RemoteIpAddress?.ToString(),
            UserAgent: httpContext.Request.Headers.UserAgent.ToString(),
            Payload: new { scope = "single", sessionPublicId = publicId }), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> RevokeMyOtherSessions(
        HttpContext httpContext,
        ISessionService sessions,
        IAuditLogger audit,
        CancellationToken ct)
    {
        var userId = ActorContext.TryGetUserId(httpContext);
        if (userId is null || !TryGetSessionId(httpContext, out var currentSessionId)) return Results.Unauthorized();

        await sessions.RevokeAllForUserExceptAsync(userId.Value, currentSessionId, ct);
        await audit.LogAsync(new AuditEvent(
            EventType: AuthEventTypes.SessionRevoked,
            Actor: httpContext.User.FindFirst(ClaimTypes.Email)?.Value ?? "unknown",
            ActorRole: ActorContext.TryGetRole(httpContext.User) ?? "unknown",
            Target: userId.Value.ToString(),
            ClientIp: httpContext.Connection.RemoteIpAddress?.ToString(),
            UserAgent: httpContext.Request.Headers.UserAgent.ToString(),
            Payload: new { scope = "others" }), ct);
        return Results.NoContent();
    }

    private static bool TryGetSessionId(HttpContext httpContext, out Guid sessionId) =>
        Guid.TryParse(httpContext.User.FindFirst("sid")?.Value, out sessionId);
}
