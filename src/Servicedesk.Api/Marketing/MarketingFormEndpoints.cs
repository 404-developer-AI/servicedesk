using Microsoft.AspNetCore.Mvc;
using Servicedesk.Api.Auth;
using Servicedesk.Infrastructure.Audit;
using Servicedesk.Infrastructure.Marketing;
using Servicedesk.Infrastructure.Settings;

namespace Servicedesk.Api.Marketing;

public sealed record MarketingFormRequest(string? Name, Guid? CategoryId, Guid[]? TagIds, bool AskName, bool AskCompany, bool IsActive, MarketingFormTexts? Texts);

/// Website is a field people don't see: whoever fills it in is a robot.
public sealed record MarketingSignupRequest(string? Email, string? FirstName, string? LastName, string? CompanyName, string? Website);

/// Sign-up forms: managing them (on the Marketing group, so behind the flag)
/// and the public side. The public pages have no session. A sign-up only sends
/// a mail; the address joins the list after the POST on the page behind the
/// link in that mail, so nobody can subscribe somebody else and a mail scanner
/// that opens the link changes nothing.
internal static class MarketingFormEndpoints
{
    public static RouteGroupBuilder MapMarketingFormEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/forms", async (IMarketingFormRepository repo, IMarketingComposer composer, ISettingsService settings, CancellationToken ct) => Results.Ok(new
        {
            items = await repo.ListAsync(ct),
            baseUrl = (await settings.GetOrAsync<string?>(SettingKeys.App.PublicBaseUrl, null, ct))?.Trim().TrimEnd('/') ?? "",
            senderError = (await composer.GetSenderAsync(ct)).Error,
        })).WithName("ListMarketingForms");

        group.MapPost("/forms", (MarketingFormRequest req, HttpContext http, IMarketingFormRepository repo, IMarketingAudienceRepository audience,
            IAuditLogger audit, CancellationToken ct) => SaveAsync(null, req, http, repo, audience, audit, ct)).WithName("CreateMarketingForm");
        group.MapPut("/forms/{id:guid}", (Guid id, MarketingFormRequest req, HttpContext http, IMarketingFormRepository repo, IMarketingAudienceRepository audience,
            IAuditLogger audit, CancellationToken ct) => SaveAsync(id, req, http, repo, audience, audit, ct)).WithName("UpdateMarketingForm");

        group.MapDelete("/forms/{id:guid}", async (Guid id, HttpContext http, IMarketingFormRepository repo, IAuditLogger audit, CancellationToken ct) =>
        {
            if (!await repo.DeleteAsync(id, ct)) return Results.NotFound();
            await MarketingApi.AuditAsync(audit, http, "marketing.form.deleted", id.ToString(), null, ct);
            return Results.NoContent();
        }).WithName("DeleteMarketingForm");
        return group;
    }

    private static async Task<IResult> SaveAsync(Guid? id, MarketingFormRequest req, HttpContext http, IMarketingFormRepository repo,
        IMarketingAudienceRepository audience, IAuditLogger audit, CancellationToken ct)
    {
        if ((MarketingApi.Text(req.Name, "Name", MarketingApi.MaxNameLength, required: true, out var name) ?? MarketingApi.TagIds(req.TagIds)) is { } error)
            return MarketingApi.BadRequest(error);
        var (textError, texts) = MarketingFormTexts.Clean(req.Texts);
        if (texts is null) return MarketingApi.BadRequest(textError!);
        // Nobody subscribes to mail they can't unsubscribe from.
        if (req.CategoryId is not { } categoryId
            || (await audience.ListCategoriesAsync(ct)).All(c => c.Id != categoryId || !c.IsActive || c.Kind != MarketingCategoryKinds.Marketing))
            return MarketingApi.BadRequest("Choose a marketing category.");

        var (result, saved) = await repo.SaveAsync(id, new MarketingFormInput(name, categoryId, req.TagIds ?? [], req.AskName, req.AskCompany, req.IsActive, texts),
            ActorContext.GetUserId(http), ct);
        if (result == MarketingWriteResult.NotFound)
            return Results.Conflict(new { error = "The form or one of its tags was deleted meanwhile. Refresh the page.", code = "stale" });
        if (result != MarketingWriteResult.Ok) return MarketingApi.Map(result, "form");
        await MarketingApi.AuditAsync(audit, http, id is null ? "marketing.form.created" : "marketing.form.updated", saved.ToString(), new { name, req.IsActive }, ct);
        return Results.Ok(new { id = saved });
    }

    public static IEndpointRouteBuilder MapMarketingSignupEndpoints(this IEndpointRouteBuilder app)
    {
        var forms = app.MapGroup("/api/marketing-forms").WithTags("MarketingSignupPublic").RequireRateLimiting("intake-public");

        forms.MapGet("/{id:guid}", async (Guid id, IMarketingFormRepository repo, ISettingsService settings, CancellationToken ct) =>
        {
            if (await repo.GetAsync(id, ct) is not { IsActive: true } form) return Results.NotFound();
            var t = form.Texts;
            return Results.Ok(new
            {
                senderName = await SenderNameAsync(settings, ct), form.AskName, form.AskCompany,
                t.Title, t.Intro, t.EmailLabel, t.FirstNameLabel, t.LastNameLabel, t.CompanyLabel, t.Consent, t.Button,
            });
        }).WithName("GetMarketingSignupForm");

        forms.MapPost("/{id:guid}", SignUpAsync).WithName("SignUpWithMarketingForm");

        var signups = app.MapGroup("/api/marketing-signups").WithTags("MarketingSignupPublic").RequireRateLimiting("intake-public");

        signups.MapGet("/{token}", async (string token, IMarketingSignupRepository repo, ISettingsService settings, HttpContext http, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return await ViewAsync(token, repo, settings, ct);
        }).WithName("GetMarketingSignup");

        signups.MapPost("/{token}", async (string token, IMarketingSignupRepository repo, ISettingsService settings, IAuditLogger audit,
            HttpContext http, CancellationToken ct) =>
        {
            if (await repo.ConfirmAsync(token, await MarketingSignupSender.LinkDaysAsync(settings, ct), ct) is not { } email) return Results.NotFound();
            if (email.Length > 0)
                await audit.LogAsync(new AuditEvent(
                    EventType: "marketing.signup.confirmed",
                    Actor: "recipient",
                    ActorRole: "anon",
                    Target: email,
                    ClientIp: http.Connection.RemoteIpAddress?.ToString(),
                    UserAgent: http.Request.Headers.UserAgent.ToString()), ct);
            return await ViewAsync(token, repo, settings, ct);
        }).WithName("ConfirmMarketingSignup");
        return app;
    }

    private static async Task<IResult> SignUpAsync(Guid id, [FromBody] MarketingSignupRequest req, IMarketingFormRepository repo, IMarketingSignupRepository signups,
        IMarketingComposer composer, ISettingsService settings, MarketingSendSignal signal, CancellationToken ct)
    {
        if (await repo.GetAsync(id, ct) is not { IsActive: true } form) return Results.NotFound();
        if (MarketingEmail.Normalize(req.Email) is not { } email) return MarketingApi.BadRequest("Enter a valid e-mail address.");
        var error = MarketingApi.Text(req.FirstName, "First name", MarketingImportService.MaxNameLength, false, out var first)
            ?? MarketingApi.Text(req.LastName, "Last name", MarketingImportService.MaxNameLength, false, out var last)
            ?? MarketingApi.Text(req.CompanyName, "Company", MarketingImportService.MaxNameLength, false, out var company);
        if (error is not null) return MarketingApi.BadRequest(error);

        // A robot gets the same answer as everyone.
        if (!string.IsNullOrEmpty(req.Website)) return Results.Ok(new { done = form.Texts.Done });
        if ((await composer.GetSenderAsync(ct)).Sender is null) return Unavailable();
        var result = await signups.AddAsync(id, new MarketingSignupInput(email, first, (req.LastName ?? "").Trim(), (req.CompanyName ?? "").Trim()),
            Math.Clamp(await settings.GetOrAsync<int>(SettingKeys.Marketing.SignupMaxPerHour, 60, ct), 1, 1000), ct);
        if (result == MarketingSignupResult.NotFound) return Results.NotFound();
        if (result == MarketingSignupResult.Busy) return Unavailable();
        signal.Wake();
        return Results.Ok(new { done = form.Texts.Done });
    }

    private static IResult Unavailable() => Results.Json(new { error = "Signing up is not possible right now. Please try again later.", code = "unavailable" },
        statusCode: StatusCodes.Status503ServiceUnavailable);

    private static async Task<IResult> ViewAsync(string token, IMarketingSignupRepository repo, ISettingsService settings, CancellationToken ct)
        => await repo.FindAsync(token, await MarketingSignupSender.LinkDaysAsync(settings, ct), ct) is not { } view ? Results.NotFound() : Results.Ok(new
        {
            senderName = await SenderNameAsync(settings, ct), email = MarketingEmail.Mask(view.Email), confirmed = view.IsConfirmed,
            title = view.Texts.ConfirmTitle, button = view.Texts.ConfirmButton, done = view.Texts.Confirmed,
        });

    private static async Task<string> SenderNameAsync(ISettingsService settings, CancellationToken ct)
        => (await settings.GetOrAsync<string?>(SettingKeys.Marketing.SenderName, null, ct))?.Trim() ?? "";
}
