using Microsoft.AspNetCore.Mvc;
using Servicedesk.Api.Auth;
using Servicedesk.Api.Tickets;
using Servicedesk.Infrastructure.Audit;
using Servicedesk.Infrastructure.Integrations.Claude;
using Servicedesk.Infrastructure.Mail.Graph;
using Servicedesk.Infrastructure.Marketing;
using Servicedesk.Infrastructure.Settings;
using Servicedesk.Infrastructure.Storage;

namespace Servicedesk.Api.Marketing;

public sealed record MarketingContentRequest(string? Subject, string? Preheader, Guid? CategoryId, MarketingDesign? Design);
public sealed record MarketingTemplateRequest(string? Name, int? Version, MarketingContentRequest? Content);
public sealed record MarketingPreviewRequest(MarketingContentRequest? Content, bool WithoutNames);
public sealed record MarketingTestRequest(MarketingContentRequest? Content, string[]? Emails);
public sealed record MarketingAiItemRequest(string? Id, string? Kind, string? Text);
public sealed record MarketingAiCallRequest(
    string? Task, string? Instruction, string? Language, string? Subject, string? Preheader, MarketingAiItemRequest[]? Items);

/// The mail designer: templates, images, preview, AI help and test mails.
/// Mapped on the Marketing group, so every route has its flag gate.
internal static class MarketingTemplateEndpoints
{
    private const int MaxTemplateName = 100;
    private const int MaxLine = 200;
    private const int MaxTestAddresses = 5;
    private const int MaxInstruction = 4000;
    /// What every mail program shows; WebP and SVG are not among them.
    private static readonly string[] ImageTypes = ["image/png", "image/jpeg", "image/gif"];

    public static RouteGroupBuilder MapMarketingTemplateEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/templates", async (IMarketingTemplateRepository repo, CancellationToken ct) =>
            Results.Ok(new { items = await repo.ListAsync(ct) })).WithName("ListMarketingTemplates");
        group.MapGet("/templates/{id:guid}", async (Guid id, IMarketingTemplateRepository repo, CancellationToken ct) =>
            await repo.GetAsync(id, ct) is { } t ? Results.Ok(t) : Results.NotFound()).WithName("GetMarketingTemplate");
        group.MapPost("/templates", Create).WithName("CreateMarketingTemplate");
        group.MapPut("/templates/{id:guid}", Update).WithName("UpdateMarketingTemplate");
        group.MapDelete("/templates/{id:guid}", async (Guid id, HttpContext http, IMarketingTemplateRepository repo,
            IAuditLogger audit, CancellationToken ct) =>
        {
            if (!await repo.DeleteAsync(id, ct)) return Results.NotFound();
            await MarketingApi.AuditAsync(audit, http, "marketing.template.deleted", id.ToString(), null, ct);
            return Results.NoContent();
        }).WithName("DeleteMarketingTemplate");

        group.MapPost("/preview", async ([FromBody] MarketingPreviewRequest req, IMarketingComposer composer, CancellationToken ct) =>
        {
            var (error, content) = Content(req.Content);
            return content is null ? MarketingApi.BadRequest(error!)
                : Results.Ok(await composer.PreviewAsync(content, req.WithoutNames ? MarketingRecipient.Nameless : MarketingRecipient.Sample, ct));
        }).WithName("PreviewMarketingMail");
        group.MapPost("/test-mail", SendTest).WithName("SendMarketingDesignTest");
        group.MapPost("/ai", RunAi).WithName("RunMarketingAi");
        group.MapPost("/images", UploadImage).WithName("UploadMarketingImage");
        group.MapGet("/images/{id:guid}", GetImage).WithName("GetMarketingImage");
        return group;
    }

    private static (string? Error, MarketingContent? Content) Content(MarketingContentRequest? req)
    {
        if (req is null) return ("The mail is missing.", null);
        var error = MarketingApi.Text(req.Subject, "Subject", MaxLine, false, out var subject)
            ?? MarketingApi.Text(req.Preheader, "Preview text", MaxLine, false, out _);
        if (error is not null) return (error, null);
        var (designError, design) = MarketingDesigns.Clean(req.Design);
        return design is null ? (designError, null)
            : (null, new MarketingContent(subject, (req.Preheader ?? "").Trim(), req.CategoryId, design));
    }

    private static async Task<IResult> Create([FromBody] MarketingTemplateRequest req, HttpContext http,
        IMarketingTemplateRepository repo, IAuditLogger audit, CancellationToken ct)
    {
        if (MarketingApi.Text(req.Name, "Name", MaxTemplateName, true, out var name) is { } nameError) return MarketingApi.BadRequest(nameError);
        var (error, content) = Content(req.Content);
        if (content is null) return MarketingApi.BadRequest(error!);
        var (result, id) = await repo.CreateAsync(name, content, ActorContext.GetUserId(http), ct);
        if (result == MarketingWriteResult.NotFound) return MarketingApi.BadRequest("This category no longer exists.");
        if (result != MarketingWriteResult.Ok) return MarketingApi.Map(result, "template");
        await MarketingApi.AuditAsync(audit, http, "marketing.template.created", id.ToString(), new { name }, ct);
        return Results.Ok(new { id });
    }

    private static async Task<IResult> Update(Guid id, [FromBody] MarketingTemplateRequest req, HttpContext http,
        IMarketingTemplateRepository repo, IAuditLogger audit, CancellationToken ct)
    {
        if (MarketingApi.Text(req.Name, "Name", MaxTemplateName, true, out var name) is { } nameError) return MarketingApi.BadRequest(nameError);
        if (req.Version is not { } version) return MarketingApi.BadRequest("The version is missing.");
        var (error, content) = Content(req.Content);
        if (content is null) return MarketingApi.BadRequest(error!);
        var (result, next) = await repo.UpdateAsync(id, version, name, content, ActorContext.GetUserId(http), ct);
        if (result != MarketingWriteResult.Ok) return MarketingApi.Map(result, "template");
        await MarketingApi.AuditAsync(audit, http, "marketing.template.updated", id.ToString(), new { name, version = next }, ct);
        return Results.Ok(new { version = next });
    }

    /// Sends what is on the screen, saved or not. A test goes out although the
    /// address unsubscribed (testing the link does exactly that), but never to
    /// a blocked address.
    private static async Task<IResult> SendTest([FromBody] MarketingTestRequest req, HttpContext http, IMarketingComposer composer,
        IMarketingSubscriberRepository subscribers, IMarketingOptOutRepository optOuts, IGraphMimeSender graph,
        IAuditLogger audit, ILoggerFactory loggers, CancellationToken ct)
    {
        var (error, content) = Content(req.Content);
        if (content is null) return MarketingApi.BadRequest(error!);
        if (req.Emails is not { Length: >= 1 and <= MaxTestAddresses })
            return MarketingApi.BadRequest($"Enter 1 to {MaxTestAddresses} addresses.");
        var emails = new List<string>();
        foreach (var input in req.Emails)
        {
            if (MarketingEmail.Normalize(input) is not { } email) return MarketingApi.BadRequest($"{input} is not a valid e-mail address.");
            if (!emails.Contains(email)) emails.Add(email);
        }
        if ((await composer.CheckAsync(content, ct)).FirstOrDefault(c => c.Severity == "error") is { } problem)
            return MarketingApi.BadRequest(problem.Message);
        foreach (var email in emails)
            if (await optOuts.IsBlockedAsync(email, ct))
                return Results.Conflict(new { error = $"{email} is blocked and gets no mail.", code = "blocked" });
        var (senderError, code, sender) = await composer.GetSenderAsync(ct);
        if (sender is null) return Results.Conflict(new { error = senderError, code });

        var sent = new List<string>();
        try
        {
            foreach (var email in emails)
            {
                var known = await subscribers.GetByEmailAsync(email, ct);
                var recipient = known is null ? MarketingRecipient.Sample with { Email = email }
                    : new MarketingRecipient(email, known.FirstName, known.LastName, known.CompanyName);
                var mime = await composer.ComposeAsync(content, sender, recipient, "[Test] ", null, ct);
                await graph.SendMimeAsync(sender.Mailbox, mime, ct);
                sent.Add(email);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            loggers.CreateLogger("Servicedesk.Marketing").LogWarning(ex, "Marketing design test mail failed.");
            var before = sent.Count > 0 ? $"Sent to {string.Join(", ", sent)}, then it failed. " : "";
            return Results.Json(new { error = $"{before}The mail could not be sent: {ex.Message}", code = "send_failed" },
                statusCode: StatusCodes.Status502BadGateway);
        }
        finally
        {
            if (sent.Count > 0)
                await MarketingApi.AuditAsync(audit, http, "marketing.design_test.sent", string.Join(", ", sent),
                    new { from = sender.Mailbox, subject = content.Subject }, CancellationToken.None);
        }
        return Results.NoContent();
    }

    private static async Task<IResult> RunAi([FromBody] MarketingAiCallRequest req, HttpContext http, IMarketingAiService ai,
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
        if (items.Length > MarketingDesigns.MaxBlocks || items.Select(i => i?.Id).Distinct().Count() != items.Length
            || items.Any(i => i?.Id is not { Length: > 0 and <= 40 } || i.Kind is not ("heading" or "text" or "button")
                              || i.Text is null or { Length: > MarketingDesigns.MaxHtmlLength }))
            return MarketingApi.BadRequest("The texts of the mail are not valid.");
        if (req.Task == MarketingAiTasks.Write && instruction.Length == 0) return MarketingApi.BadRequest("Describe what the mail is about.");

        var request = new MarketingAiRequest(req.Task, instruction, language, (req.Subject ?? "").Trim(), (req.Preheader ?? "").Trim(),
            items.Select(i => new MarketingAiItem(i.Id!, i.Kind!, i.Kind == "text" ? MarketingHtml.Sanitize(i.Text) : i.Text!.Trim())).ToList());
        try
        {
            var (call, text) = await ai.RunAsync(request, ActorContext.GetUserId(http), ct);
            await MarketingApi.AuditAsync(audit, http, ClaudeEventTypes.MarketingRequested, null, new { task = req.Task, outcome = call.Outcome.ToString() }, ct);
            if (text is not null) return Results.Ok(text);
            return call.Outcome == ClaudeProposalOutcome.Ok
                ? Results.Json(new { error = "The AI answer was incomplete. Try again, or with fewer blocks.", code = "ai_incomplete" },
                    statusCode: StatusCodes.Status502BadGateway)
                : Results.Conflict(new { error = call.Message, code = "ai_unavailable" });
        }
        catch (ClaudeApiException ex)
        {
            await MarketingApi.AuditAsync(audit, http, ClaudeEventTypes.MarketingRequested, null, new { task = req.Task, outcome = "error" }, ct);
            return Results.Json(new { error = "The AI service gave an error: " + ex.Message, code = "ai_error" },
                statusCode: StatusCodes.Status502BadGateway);
        }
    }

    private static async Task<IResult> UploadImage(HttpContext http, IMarketingTemplateRepository repo, IBlobStore blobs,
        ISettingsService settings, IAuditLogger audit, CancellationToken ct)
    {
        var received = await UploadReceiver.ReceiveAsync(http, blobs, settings, ct, imagesOnly: true);
        if (received.Error is not null) return received.Error;
        var (fileName, mimeType, write) = received.Ok!.Value;
        // A refused file stays unreferenced; the blob GC reclaims it.
        if (!ImageTypes.Contains(mimeType)) return MarketingApi.BadRequest("Use a PNG, JPEG or GIF image: not every mail program shows other types.");
        var maxKb = await settings.GetOrAsync<int>(SettingKeys.Marketing.MaxImagesKb, 1500, ct);
        if (write.SizeBytes > maxKb * 1024L) return MarketingApi.BadRequest($"This image is too large for a mail (at most {maxKb} KB).");
        var id = await repo.AddImageAsync(write.ContentHash, write.SizeBytes, mimeType, fileName, ct);
        await MarketingApi.AuditAsync(audit, http, "marketing.image.uploaded", id.ToString(), new { fileName, mimeType, size = write.SizeBytes }, ct);
        return Results.Ok(new { id });
    }

    private static async Task<IResult> GetImage(Guid id, HttpContext http, IMarketingTemplateRepository repo, IBlobStore blobs, CancellationToken ct)
    {
        if ((await repo.GetImagesAsync([id], ct)).FirstOrDefault() is not { } image) return Results.NotFound();
        if (await blobs.OpenReadAsync(image.ContentHash, ct) is not { } stream) return Results.NotFound();
        // The bytes behind an image id never change.
        http.Response.Headers.CacheControl = "private, max-age=604800";
        return AttachmentResponse.File(stream, image.MimeType, image.FileName, true);
    }
}
