using Microsoft.AspNetCore.Mvc;
using Servicedesk.Infrastructure.Marketing;

namespace Servicedesk.Api.Marketing;

public sealed record MarketingTicketRequest(string? Message);

/// The links in a sent marketing mail. No session: the token of the mail is
/// the only credential (looked up by its hash); CSRF-exempt and rate-limited
/// like the other public token pages. A link only ever leads to an address
/// that stands in the mail itself, and a GET never changes more than a count.
public static class MarketingLinkEndpoints
{
    /// Anonymous marketing paths followed by a token: the rate limit counts per token.
    public static readonly string[] PublicPrefixes = ["/api/marketing-preferences/", "/api/marketing-links/", "/api/marketing-forms/", "/api/marketing-signups/"];

    private const int MaxMessage = 2000;

    /// A transparent GIF of one pixel.
    private static readonly byte[] Pixel = Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7");

    public static IEndpointRouteBuilder MapMarketingLinkEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/marketing-links").WithTags("MarketingLinksPublic").RequireRateLimiting("intake-public");

        group.MapGet("/{token}/open.gif", async (string token, IMarketingLinkService links, HttpContext http, CancellationToken ct) =>
        {
            await links.RecordOpenAsync(token, ct);
            // Shown inside a webmail page, so on another site.
            http.Response.Headers["Cross-Origin-Resource-Policy"] = "cross-origin";
            http.Response.Headers.CacheControl = "no-store";
            return Results.Bytes(Pixel, "image/gif");
        }).WithName("MarketingMailOpened");

        group.MapGet("/{token}/{key}", async (string token, string key, IMarketingLinkService links, HttpContext http, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return await links.FollowAsync(token, key, ct) is { } url
                ? Results.Redirect(url)
                : Results.Text("This link is not valid. Check that you opened the complete link from the mail.", statusCode: StatusCodes.Status404NotFound);
        }).WithName("FollowMarketingLink");

        group.MapGet("/{token}/ticket/{blockId}", async (string token, string blockId, IMarketingLinkService links, CancellationToken ct) =>
            await links.GetTicketPageAsync(token, blockId, ct) is { } page ? Results.Ok(page) : Results.NotFound()).WithName("GetMarketingTicketPage");

        group.MapPost("/{token}/ticket/{blockId}", async (string token, string blockId, [FromBody] MarketingTicketRequest req,
            IMarketingLinkService links, CancellationToken ct) =>
        {
            var message = req.Message ?? "";
            if (message.Length > MaxMessage) return MarketingApi.BadRequest($"Use at most {MaxMessage} characters.");
            var (result, page) = await links.RequestTicketAsync(token, blockId, message, ct);
            return result switch
            {
                MarketingTicketResult.Ok => Results.Ok(page),
                MarketingTicketResult.NotFound => Results.NotFound(),
                MarketingTicketResult.Busy => Results.Conflict(new { error = "Your request is being handled. Refresh this page in a minute.", code = "busy" }),
                _ => Results.Json(new { error = "Your request can't be registered right now. Please reply to the mail instead.", code = "unavailable" },
                    statusCode: StatusCodes.Status503ServiceUnavailable),
            };
        }).WithName("RequestMarketingTicket");
        return app;
    }
}
