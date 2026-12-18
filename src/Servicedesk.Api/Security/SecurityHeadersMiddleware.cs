using Microsoft.Extensions.Primitives;

namespace Servicedesk.Api.Security;

/// Writes a fixed set of security headers on every response. Kept separate from
/// the CSP middleware so CSP (dynamic, per-request nonce) can live and evolve
/// without touching the static ones.
public sealed class SecurityHeadersMiddleware
{
    private readonly RequestDelegate _next;

    public SecurityHeadersMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public Task InvokeAsync(HttpContext context)
    {
        // Attachment responses must be framable by our own origin so the
        // PDF/image preview lightbox can load them in an <iframe>. Anywhere
        // else stays DENY to prevent clickjacking.
        var allowSameOriginFrame = IsAttachmentDownload(context.Request.Path);
        // Customer-portal documents embed the cross-origin Cloudflare
        // Turnstile challenge frame, which cross-origin isolation
        // (COEP: require-corp) would block. The portal has no need for
        // isolation (no SharedArrayBuffer / high-res timers), so COEP is
        // omitted on exactly those documents; COOP/CORP stay.
        var portalPage = ContentSecurityPolicyMiddleware.IsPortalPage(context.Request);
        var apiResponse = context.Request.Path.StartsWithSegments("/api");

        context.Response.OnStarting(state =>
        {
            var ctx = (HttpContext)state!;
            var headers = ctx.Response.Headers;
            headers["X-Content-Type-Options"] = "nosniff";
            headers["X-Frame-Options"] = allowSameOriginFrame ? "SAMEORIGIN" : "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            // The open pixel of a marketing mail is shown on other sites (webmail).
            if (!headers.ContainsKey("Cross-Origin-Resource-Policy")) headers["Cross-Origin-Resource-Policy"] = "same-origin";
            if (!portalPage) headers["Cross-Origin-Embedder-Policy"] = "require-corp";
            // API data (tickets, notes, contacts) is never written to the
            // browser's HTTP cache, so nothing is left on a shared or lost
            // device and the back button after sign-out shows no data. An
            // endpoint that chose its own policy (attachments, avatars:
            // `private, max-age` + ETag) keeps it.
            if (apiResponse && !headers.ContainsKey("Cache-Control")) headers["Cache-Control"] = "no-store";
            headers.Remove("Server");
            headers.Remove("X-Powered-By");
            return Task.CompletedTask;
        }, context);

        return _next(context);
    }

    private static bool IsAttachmentDownload(PathString path)
    {
        // Matches both attachment surfaces so the preview-lightbox iframe
        // can load either:
        //   /api/tickets/{ticketId}/attachments/{attachmentId}
        //   /api/tickets/{ticketId}/mail/{mailId}/attachments/{attachmentId}
        if (!path.HasValue) return false;
        var v = path.Value!;
        return v.StartsWith("/api/tickets/", StringComparison.OrdinalIgnoreCase)
            && v.Contains("/attachments/", StringComparison.OrdinalIgnoreCase);
    }
}
