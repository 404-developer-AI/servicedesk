using System.Net;
using Microsoft.AspNetCore.Mvc;
using Servicedesk.Api.Auth;
using Servicedesk.Infrastructure.Audit;
using Servicedesk.Infrastructure.Mail.Graph;
using Servicedesk.Infrastructure.Marketing;
using Servicedesk.Infrastructure.Settings;
using Servicedesk.Infrastructure.Storage;

namespace Servicedesk.Api.Marketing;

/// Settings → Mail → Marketing: the logo, and one real test mail from the
/// marketing mailbox. The mail carries the headers behind the unsubscribe button of mail
/// programs, with a working link for the test address, so the admin can see
/// in a real inbox that Exchange keeps them.
internal static class MarketingAdminEndpoints
{
    public static IEndpointRouteBuilder MapMarketingAdminEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/admin/marketing/test-mail", SendTestMail)
            .WithTags("Settings")
            .RequireAuthorization(AuthorizationPolicies.RequireAdmin)
            .WithName("SendMarketingTestMail");
        // An admin sets the logo without having the Marketing flag.
        var logo = app.MapGroup("/api/admin/marketing/logo").WithTags("Settings").RequireAuthorization(AuthorizationPolicies.RequireAdmin);
        logo.MapGet("", GetLogo).WithName("GetMarketingLogo");
        logo.MapPost("", SetLogo).WithName("SetMarketingLogo");
        return app;
    }

    private static async Task<IResult> GetLogo(HttpContext http, ISettingsService settings, IMarketingTemplateRepository repo, IBlobStore blobs, CancellationToken ct)
    {
        if ((await MarketingBrand.ReadAsync(settings, ct)).LogoImageId is not { } id) return Results.NotFound();
        var result = await MarketingTemplateEndpoints.GetImage(id, http, repo, blobs, ct);
        http.Response.Headers.CacheControl = "no-store"; // the address stays, the logo may change
        return result;
    }

    private static async Task<IResult> SetLogo(HttpContext http, ISettingsService settings, IMarketingTemplateRepository repo, IBlobStore blobs,
        IAuditLogger audit, CancellationToken ct)
    {
        var (error, id) = await MarketingTemplateEndpoints.StoreImageAsync(http, repo, blobs, settings, audit, ct);
        if (error is not null) return error;
        var (actor, role) = ActorContext.Resolve(http);
        await settings.SetAsync(SettingKeys.Marketing.BrandLogoImageId, id.ToString(), actor, role, ct);
        return Results.Ok(new { id });
    }

    private static async Task<IResult> SendTestMail([FromBody] MarketingEmailRequest req, HttpContext http,
        IMarketingComposer composer, IMarketingOptOutRepository optOuts, IGraphMimeSender graph,
        IAuditLogger audit, ILoggerFactory loggers, CancellationToken ct)
    {
        if (MarketingEmail.Normalize(req.Email) is not { } to) return MarketingApi.BadRequest("Enter a valid e-mail address.");
        var (error, code, sender) = await composer.GetSenderAsync(ct);
        if (sender is null) return code == "queue_mailbox" ? Results.Conflict(new { error, code }) : MarketingApi.BadRequest(error!);

        var token = await optOuts.GetOrCreateTokenAsync(to, ct);
        var page = sender.BaseUrl + MarketingComposer.PreferencesPagePath + token;
        const string explain = "This is a test of the marketing mailbox. The unsubscribe button of your mail program and the link below "
            + "are real: using them unsubscribes this address from marketing mail.";
        var mail = new MarketingMail(sender.Mailbox, sender.Name, to, "Marketing test mail",
            $"<p>{explain}</p><p><a href=\"{WebUtility.HtmlEncode(page)}\">Mail preferences</a></p>",
            $"{explain}\r\n\r\nMail preferences: {page}",
            sender.BaseUrl + MarketingComposer.PreferencesApiPath + token + "/one-click");
        try
        {
            await graph.SendMimeAsync(sender.Mailbox, MarketingMime.Build(mail), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            loggers.CreateLogger("Servicedesk.Marketing").LogWarning(ex, "Marketing test mail failed.");
            return Results.Json(new { error = "Microsoft 365 refused the mail: " + ex.Message, code = "graph_error" },
                statusCode: StatusCodes.Status502BadGateway);
        }
        await MarketingApi.AuditAsync(audit, http, "marketing.test_mail.sent", to, new { from = sender.Mailbox }, ct);
        return Results.NoContent();
    }
}
