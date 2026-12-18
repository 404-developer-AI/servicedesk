using Microsoft.AspNetCore.Mvc;
using Servicedesk.Api.Auth;
using Servicedesk.Infrastructure.Audit;
using Servicedesk.Infrastructure.Integrations.Claude;
using Servicedesk.Infrastructure.Marketing;

namespace Servicedesk.Api.Marketing;

public sealed record MarketingAiItemRequest(string? Id, string? Kind, string? Text);
public sealed record MarketingAiCallRequest(
    string? Task, string? Instruction, string? Language, string? Subject, string? Preheader, MarketingAiItemRequest[]? Items);
public sealed record MarketingAiPageRequest(string? Url);
public sealed record MarketingAiDesignCallRequest(string? Briefing, string? Wish, string? Language, MarketingContentRequest? Current,
    string? PageUrl, bool LinkToPage, Guid[]? ImageIds);

/// The AI help of the mail designer: work on the texts, read the page a mail
/// is about, and design a whole mail. Mapped on the Marketing group, so every
/// route has its flag gate.
internal static class MarketingAiEndpoints
{
    private const int MaxInstruction = 4000;
    private const int MaxLine = 200;

    public static RouteGroupBuilder MapMarketingAiEndpoints(this RouteGroupBuilder group)
    {
        group.MapPost("/ai", RunTexts).WithName("RunMarketingAi");
        // Each call makes this server open a website.
        group.MapPost("/ai/page", ReadPage).WithName("ReadMarketingAiPage").RequireRateLimiting("bulk");
        group.MapPost("/ai/design", Design).WithName("DesignMarketingAi").RequireRateLimiting("bulk");
        return group;
    }

    private static async Task<IResult> RunTexts([FromBody] MarketingAiCallRequest req, HttpContext http, IMarketingAiService ai,
        IAuditLogger audit, CancellationToken ct)
    {
        if (req.Task is null || !MarketingAiTasks.All.Contains(req.Task)) return MarketingApi.BadRequest("Unknown task.");
        var instruction = (req.Instruction ?? "").Trim();
        if (instruction.Length > MaxInstruction) return MarketingApi.BadRequest($"Use at most {MaxInstruction} characters.");
        var error = MarketingApi.Text(req.Language, "Language", 40, req.Task == MarketingAiTasks.Translate, out var language)
            ?? MarketingApi.Text(req.Subject, "Subject", MaxLine, false, out _)
            ?? MarketingApi.Text(req.Preheader, "Preview text", MaxLine, false, out _);
        if (error is not null) return MarketingApi.BadRequest(error);
        var items = req.Items ?? [];
        if (items.Length > MarketingAiTasks.MaxItems || items.Select(i => i?.Id).Distinct().Count() != items.Length
            || items.Any(i => i?.Id is not { Length: > 0 and <= 60 } || i.Kind is not ("heading" or "text" or "button")
                              || i.Text is null or { Length: > MarketingDesigns.MaxHtmlLength }))
            return MarketingApi.BadRequest("The texts of the mail are not valid.");

        var request = new MarketingAiRequest(req.Task, instruction, language, (req.Subject ?? "").Trim(), (req.Preheader ?? "").Trim(),
            items.Select(i => new MarketingAiItem(i.Id!, i.Kind!, i.Kind == "text" ? MarketingHtml.Sanitize(i.Text) : i.Text!.Trim())).ToList());
        return await RunAsync(http, audit, new { task = req.Task }, () => ai.RunAsync(request, ActorContext.GetUserId(http), ct), ct);
    }

    private static async Task<IResult> ReadPage([FromBody] MarketingAiPageRequest req, HttpContext http, IMarketingPageReader reader,
        IAuditLogger audit, CancellationToken ct)
    {
        if (MarketingApi.Text(req.Url, "Web page", MarketingDesigns.MaxUrlLength, true, out var url) is { } error) return MarketingApi.BadRequest(error);
        try
        {
            var page = await reader.ReadAsync(url, ct);
            var pictures = await reader.PicturesAsync(page, ct);
            await MarketingApi.AuditAsync(audit, http, "marketing.page.read", page.Url, new { pictures = pictures.Count }, ct);
            return Results.Ok(new
            {
                page.Url, page.Title, page.Description,
                images = pictures.Select(p => new { p.Alt, dataUrl = $"data:{p.MimeType};base64,{Convert.ToBase64String(p.Bytes)}" }),
            });
        }
        catch (MarketingPageException ex)
        {
            await MarketingApi.AuditAsync(audit, http, "marketing.page.refused", url, new { reason = ex.Message }, ct);
            return Unreadable(ex);
        }
    }

    private static async Task<IResult> Design([FromBody] MarketingAiDesignCallRequest req, HttpContext http, IMarketingAiDesigner designer,
        IMarketingPageReader reader, IAuditLogger audit, CancellationToken ct)
    {
        var briefing = (req.Briefing ?? "").Trim();
        var wish = (req.Wish ?? "").Trim();
        if (briefing.Length > MaxInstruction || wish.Length > MaxInstruction) return MarketingApi.BadRequest($"Use at most {MaxInstruction} characters.");
        if (briefing.Length == 0 && req.Current is null) return MarketingApi.BadRequest("Describe what the mail is about.");
        if (MarketingApi.Text(req.Language, "Language", 40, false, out var language) is { } error
            || (error = MarketingApi.Text(req.PageUrl, "Web page", MarketingDesigns.MaxUrlLength, false, out var pageUrl)) is not null)
            return MarketingApi.BadRequest(error);
        var imageIds = (req.ImageIds ?? []).Distinct().ToList();
        if (imageIds.Count > MarketingAiDesigner.MaxImages) return MarketingApi.BadRequest($"Choose at most {MarketingAiDesigner.MaxImages} images.");
        MarketingContent? current = null;
        if (req.Current is not null)
        {
            (var contentError, current) = MarketingTemplateEndpoints.Content(req.Current);
            if (current is null) return MarketingApi.BadRequest(contentError!);
        }
        if (wish.Length > 0 && current is null) return MarketingApi.BadRequest("There is no mail to change yet.");

        MarketingPage? page = null;
        try { if (pageUrl.Length > 0) page = await reader.ReadAsync(pageUrl, ct); }
        catch (MarketingPageException ex) { return Unreadable(ex); }

        var request = new MarketingAiDesignRequest(briefing, wish, language, current, page, req.LinkToPage, imageIds);
        return await RunAsync(http, audit, new { task = "design", page = page?.Url, images = imageIds.Count },
            () => designer.DesignAsync(request, ActorContext.GetUserId(http), ct), ct);
    }

    private static IResult Unreadable(MarketingPageException ex)
        => Results.UnprocessableEntity(new { error = ex.Message, code = "page_unreadable" });

    /// One AI call with its audit row and the same errors for every kind.
    private static async Task<IResult> RunAsync<T>(HttpContext http, IAuditLogger audit, object details,
        Func<Task<(ClaudeProposalResult Call, T? Answer)>> run, CancellationToken ct) where T : class
    {
        Task Log(string outcome) => MarketingApi.AuditAsync(audit, http, ClaudeEventTypes.MarketingRequested, null, new { details, outcome }, ct);
        try
        {
            var (call, answer) = await run();
            await Log(call.Outcome.ToString());
            if (answer is not null) return Results.Ok(answer);
            return call.Outcome == ClaudeProposalOutcome.Ok
                ? Results.Json(new { error = "The AI answer was incomplete. Try again, or with a shorter mail.", code = "ai_incomplete" },
                    statusCode: StatusCodes.Status502BadGateway)
                : Results.Conflict(new { error = call.Message, code = "ai_unavailable" });
        }
        catch (ClaudeApiException ex)
        {
            await Log("error");
            return Results.Json(new { error = "The AI service gave an error: " + ex.Message, code = "ai_error" },
                statusCode: StatusCodes.Status502BadGateway);
        }
    }
}
