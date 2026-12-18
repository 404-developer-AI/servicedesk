using Microsoft.AspNetCore.Mvc;
using Servicedesk.Api.Auth;
using Servicedesk.Infrastructure.Access;
using Servicedesk.Infrastructure.Audit;
using Servicedesk.Infrastructure.Marketing;
using Servicedesk.Infrastructure.Settings;

namespace Servicedesk.Api.Marketing;

public sealed record MarketingMailingRequest(string? Name, Guid? TemplateId, string? Audience, Guid? SegmentId, bool? TrackOpens = null, bool? TrackClicks = null,
    MarketingTestInput? Test = null);

/// Version: A or B.
public sealed record MarketingWinnerRequest(string? Version);

/// <paramref name="TemplateVersion"/> (of both versions in an A/B test) and <paramref name="Recipients"/> are
/// what the user saw; a change since then stops the send.
public sealed record MarketingSendRequest(int? TemplateVersion, int? Recipients, bool Confirmed, DateTime? ScheduledUtc, int? TestTemplateVersion = null);

/// Mailings and the review list. Mapped on the Marketing group, so every
/// route has its flag gate.
internal static class MarketingMailingEndpoints
{
    private const int MaxName = 100;
    private static readonly string[] Filters = ["all", "sent", "waiting", "undelivered", "failed", "skipped", "replied", "autoreply", "opened", "clicked", "requested"];

    public static RouteGroupBuilder MapMarketingMailingEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/mailings", async (IMarketingMailingRepository repo, CancellationToken ct) =>
            Results.Ok(new { items = await repo.ListAsync(ct) })).WithName("ListMarketingMailings");
        group.MapGet("/mailings/{id:guid}", async (Guid id, IMarketingMailingRepository repo, CancellationToken ct) =>
            await repo.GetAsync(id, ct) is { } m ? Results.Ok(m) : Results.NotFound()).WithName("GetMarketingMailing");
        group.MapPost("/mailings", Create).WithName("CreateMarketingMailing");
        group.MapPut("/mailings/{id:guid}", Update).WithName("UpdateMarketingMailing");
        group.MapDelete("/mailings/{id:guid}", async (Guid id, HttpContext http, IMarketingMailingRepository repo, IAuditLogger audit, CancellationToken ct) =>
        {
            var result = await repo.DeleteDraftAsync(id, ct);
            if (result == MarketingWriteResult.Ok) await MarketingApi.AuditAsync(audit, http, "marketing.mailing.deleted", id.ToString(), null, ct);
            return MarketingApi.Map(result, "mailing", "Only a draft can be deleted.");
        }).WithName("DeleteMarketingMailing");

        group.MapGet("/mailings/{id:guid}/check", Check).WithName("CheckMarketingMailing");
        group.MapGet("/mailings/{id:guid}/preview", Preview).WithName("PreviewMarketingMailing");
        group.MapGet("/mailings/{id:guid}/recipients", Recipients).WithName("ListMarketingMailingRecipients");
        group.MapPost("/mailings/{id:guid}/send", Send).WithName("SendMarketingMailing");

        group.MapPost("/mailings/{id:guid}/pause", (Guid id, HttpContext http, IMarketingMailingRepository repo, IAuditLogger audit, CancellationToken ct) =>
            ChangeAsync(id, http, audit, "paused", repo.PauseAsync(id, MarketingPauseCodes.User, "", ct), ct)).WithName("PauseMarketingMailing");
        group.MapPost("/mailings/{id:guid}/resume", async (Guid id, HttpContext http, IMarketingMailingRepository repo, IAuditLogger audit,
            MarketingSendSignal signal, CancellationToken ct) =>
        {
            var result = await ChangeAsync(id, http, audit, "resumed", repo.ResumeAsync(id, ActorContext.GetUserId(http), ct), ct);
            signal.Wake();
            return result;
        }).WithName("ResumeMarketingMailing");
        group.MapPost("/mailings/{id:guid}/cancel", (Guid id, HttpContext http, IMarketingMailingRepository repo, IAuditLogger audit, CancellationToken ct) =>
            ChangeAsync(id, http, audit, "cancelled", repo.CancelAsync(id, ct), ct)).WithName("CancelMarketingMailing");
        group.MapPost("/mailings/{id:guid}/retry", async (Guid id, HttpContext http, IMarketingMailingRepository repo, IAuditLogger audit,
            MarketingSendSignal signal, CancellationToken ct) =>
        {
            var retried = await repo.RetryAsync(id, ActorContext.GetUserId(http), ct);
            if (retried > 0) await MarketingApi.AuditAsync(audit, http, "marketing.mailing.retried", id.ToString(), new { mails = retried }, ct);
            signal.Wake();
            return Results.Ok(new { retried });
        }).WithName("RetryMarketingMailing");

        group.MapPost("/mailings/{id:guid}/resend", async (Guid id, HttpContext http, IMarketingMailingRepository repo, IAuditLogger audit, CancellationToken ct) =>
        {
            var (result, draftId) = await repo.CreateResendAsync(id, ActorContext.GetUserId(http), ct);
            if (result == MarketingWriteResult.NotFound)
                return Results.Conflict(new { error = "This is only possible for a finished mailing whose clicks were measured.", code = "no_resend" });
            if (result != MarketingWriteResult.Ok) return Results.Conflict(new { error = "This mailing was already sent again.", code = "in_use" });
            await MarketingApi.AuditAsync(audit, http, "marketing.mailing.created", draftId.ToString(), new { resendOf = id }, ct);
            return Results.Ok(new { id = draftId });
        }).WithName("ResendMarketingMailing");
        group.MapGet("/mailings/{id:guid}/links", async (Guid id, IMarketingMailingRepository repo, IMarketingTrackingRepository tracking, CancellationToken ct) =>
        {
            if (await repo.GetContentAsync(id, false, ct) is not { } content) return Results.Ok(new { items = Array.Empty<object>() });
            var links = MarketingMailLinks.Of(content.Design);
            // With an A/B test the links of both versions.
            if (await repo.GetContentAsync(id, true, ct) is { } other) links = [.. links.Concat(MarketingMailLinks.Of(other.Design)).DistinctBy(l => l.Target)];
            var clicks = (await tracking.ListClicksAsync(id, ct)).ToDictionary(c => c.Target);
            return Results.Ok(new
            {
                items = links.Select(l => new
                {
                    label = l.Label, url = l.BlockId is null ? l.Target : null,
                    people = clicks.GetValueOrDefault(l.Target)?.People ?? 0, clicks = clicks.GetValueOrDefault(l.Target)?.Clicks ?? 0,
                }).OrderByDescending(l => l.people),
            });
        }).WithName("ListMarketingMailingLinks");
        group.MapGet("/mailings/{id:guid}/test", async (Guid id, IMarketingTestRepository tests, CancellationToken ct) =>
            Results.Ok(await tests.GetStateAsync(id, ct))).WithName("GetMarketingMailingTest");
        group.MapPost("/mailings/{id:guid}/winner", async (Guid id, [FromBody] MarketingWinnerRequest req, HttpContext http, IMarketingTestRepository tests,
            IAuditLogger audit, MarketingSendSignal signal, CancellationToken ct) =>
        {
            if (req.Version is not ("A" or "B")) return MarketingApi.BadRequest("Choose version A or B.");
            if (!await tests.ChooseAsync(id, req.Version, ct)) return Results.Conflict(new { error = "The winner was already chosen. Refresh the page.", code = "state_changed" });
            await MarketingApi.AuditAsync(audit, http, "marketing.mailing.winner_chosen", id.ToString(), new { req.Version }, ct);
            signal.Wake();
            return Results.NoContent();
        }).WithName("ChooseMarketingMailingWinner");
        group.MapGet("/overview", async (IMarketingTrackingRepository tracking, CancellationToken ct) =>
            Results.Ok(await tracking.GetListNumbersAsync(ct))).WithName("GetMarketingOverview");

        group.MapGet("/status", Status).WithName("GetMarketingStatus");
        group.MapGet("/review", async (IMarketingInboxRepository inbox, CancellationToken ct) =>
            Results.Ok(new { items = await inbox.ListReviewAsync(ct) })).WithName("ListMarketingReview");
        group.MapPost("/review/{id:guid}/ticket", CreateTicket).WithName("CreateMarketingReviewTicket");
        group.MapPost("/review/{id:guid}/dismiss", async (Guid id, HttpContext http, IMarketingInboxRepository inbox, IAuditLogger audit, CancellationToken ct) =>
        {
            if (await inbox.TakeReviewAsync(id, ActorContext.GetUserId(http), ct) is null) return Handled();
            await MarketingApi.AuditAsync(audit, http, "marketing.review.dismissed", id.ToString(), null, ct);
            return Results.NoContent();
        }).WithName("DismissMarketingReview");
        return group;
    }

    /// The audience of a resend is fixed.
    private static (string? Error, MarketingMailingInput? Input) Input(MarketingMailingRequest req, bool resend = false)
    {
        if (MarketingApi.Text(req.Name, "Name", MaxName, true, out var name) is { } error) return (error, null);
        var (testError, test) = MarketingMailingTests.Input(req.Test);
        if (testError is not null) return (testError, null);
        if (resend) return (null, new MarketingMailingInput(name, req.TemplateId, MarketingAudiences.Resend, null, req.TrackOpens, req.TrackClicks, test));
        if (req.Audience is not (MarketingAudiences.Everyone or MarketingAudiences.Segment)) return ("Choose who gets the mailing.", null);
        return (null, new MarketingMailingInput(name, req.TemplateId, req.Audience, req.Audience == MarketingAudiences.Segment ? req.SegmentId : null,
            req.TrackOpens, req.TrackClicks, test));
    }

    private static async Task<IResult> Create([FromBody] MarketingMailingRequest req, HttpContext http, IMarketingMailingRepository repo,
        IAuditLogger audit, CancellationToken ct)
    {
        var (error, input) = Input(req);
        if (input is null) return MarketingApi.BadRequest(error!);
        var (result, id) = await repo.CreateAsync(input, ActorContext.GetUserId(http), ct);
        if (result != MarketingWriteResult.Ok) return MarketingApi.BadRequest("The template or segment no longer exists.");
        await MarketingApi.AuditAsync(audit, http, "marketing.mailing.created", id.ToString(), new { input.Name }, ct);
        return Results.Ok(new { id });
    }

    private static async Task<IResult> Update(Guid id, [FromBody] MarketingMailingRequest req, HttpContext http, IMarketingMailingRepository repo,
        IAuditLogger audit, CancellationToken ct)
    {
        if (await repo.GetAsync(id, ct) is not { } mailing) return Results.NotFound();
        var (error, input) = Input(req, mailing.ResendOfId is not null);
        if (input is null) return MarketingApi.BadRequest(error!);
        var result = await repo.UpdateAsync(id, input, ct);
        if (result == MarketingWriteResult.Ok) await MarketingApi.AuditAsync(audit, http, "marketing.mailing.updated", id.ToString(), new { input.Name }, ct);
        return MarketingApi.Map(result, "mailing, template or segment", "This mailing was already started.");
    }

    /// Everything needed to send a draft, or the first thing that is missing.
    private sealed record Plan(MarketingTemplate Template, MarketingTagRules Rules, string AudienceLabel, MarketingCategory Category);

    private static async Task<(string? Error, Plan? Plan)> PlanAsync(MarketingMailing mailing, IMarketingTemplateRepository templates,
        IMarketingAudienceRepository audience, CancellationToken ct)
    {
        if (mailing.TemplateId is not { } templateId || await templates.GetAsync(templateId, ct) is not { } template) return ("Choose a template.", null);
        if (template.Content.CategoryId is not { } categoryId
            || (await audience.ListCategoriesAsync(ct)).FirstOrDefault(c => c.Id == categoryId && c.IsActive) is not { } category)
            return ("Choose a mail category in the template: recipients unsubscribe per category.", null);
        if (mailing.Audience == MarketingAudiences.Everyone) return (null, new Plan(template, MarketingTagRules.Everyone, "Everyone on the list", category));
        if (mailing.ResendOfId is { } earlier)
            return (null, new Plan(template, MarketingTagRules.Everyone with { ResendOf = earlier }, mailing.AudienceLabel, category));
        if (mailing.SegmentId is not { } segmentId || await audience.GetSegmentRulesAsync(segmentId, ct) is not { } rules) return ("Choose a segment.", null);
        return (null, new Plan(template, rules, mailing.AudienceLabel, category));
    }

    /// What the draft says, else the settings; nothing by default for service mail.
    private static async Task<MarketingTracking> TrackingAsync(MarketingMailing mailing, Plan? plan, ISettingsService settings, CancellationToken ct)
    {
        var measure = plan?.Category.Kind != MarketingCategoryKinds.Service;
        return new MarketingTracking(
            mailing.TrackOpens ?? (measure && await settings.GetOrAsync<bool>(SettingKeys.Marketing.TrackOpens, true, ct)),
            mailing.TrackClicks ?? (measure && await settings.GetOrAsync<bool>(SettingKeys.Marketing.TrackClicks, true, ct)));
    }

    private static async Task<IResult> Check(Guid id, IMarketingMailingRepository repo, IMarketingTemplateRepository templates,
        IMarketingAudienceRepository audience, IMarketingComposer composer, ISettingsService settings, CancellationToken ct)
    {
        if (await repo.GetAsync(id, ct) is not { } mailing) return Results.NotFound();
        var (error, plan) = await PlanAsync(mailing, templates, audience, ct);
        var checks = new List<MarketingCheck>();
        MarketingTestPlan? test = null;
        if (error is not null) checks.Add(MarketingCheck.Error(error));
        if ((await composer.GetSenderAsync(ct)).Error is { } senderError) checks.Add(MarketingCheck.Error(senderError));
        MarketingAudienceCount? count = null;
        if (plan is not null)
        {
            count = await repo.CountAudienceAsync(plan.Rules, plan.Category.Id, ct);
            if (count.Reachable == 0) checks.Add(MarketingCheck.Error("Nobody in this audience can get this mail."));
            checks.AddRange(await composer.CheckAsync(plan.Template.Content, ct));
            (var testChecks, test) = await MarketingMailingTests.PlanAsync(mailing, plan.Template, await TrackingAsync(mailing, plan, settings, ct),
                count.Reachable, checks, templates, composer, ct);
            checks = [.. checks.Concat(testChecks).OrderBy(c => c.Severity == "error" ? 0 : 1)];
        }
        return Results.Ok(new
        {
            templateVersion = plan?.Template.Version,
            testTemplateVersion = test?.TemplateVersion,
            count,
            checks,
            tracking = await TrackingAsync(mailing, plan, settings, ct),
            threshold = await settings.GetOrAsync<int>(SettingKeys.Marketing.ConfirmThreshold, 500, ct),
            ratePerMinute = await settings.GetOrAsync<int>(SettingKeys.Marketing.SendRatePerMinute, 20, ct),
            maxPerDay = await settings.GetOrAsync<int>(SettingKeys.Marketing.MaxPerDay, 2000, ct),
            maxScheduleDays = await settings.GetOrAsync<int>(SettingKeys.Marketing.MaxScheduleDays, 90, ct),
        });
    }

    private static async Task<IResult> Send(Guid id, [FromBody] MarketingSendRequest req, HttpContext http, IMarketingMailingRepository repo,
        IMarketingTemplateRepository templates, IMarketingAudienceRepository audience, IMarketingComposer composer, ISettingsService settings,
        IQueueAccessService queues, MarketingSendSignal signal, IAuditLogger audit, TimeProvider clock, CancellationToken ct)
    {
        if (await repo.GetAsync(id, ct) is not { } mailing) return Results.NotFound();
        if (mailing.State != MarketingMailingStates.Draft) return MarketingApi.Map(MarketingWriteResult.InUse, "mailing", "This mailing was already started.");
        var (error, plan) = await PlanAsync(mailing, templates, audience, ct);
        if (plan is null) return MarketingApi.BadRequest(error!);
        if (plan.Template.Version != req.TemplateVersion)
            return Results.Conflict(new { error = "The template changed since you checked it. Look at it again before you send.", code = "template_changed" });
        var tracking = await TrackingAsync(mailing, plan, settings, ct);
        var checks = await composer.CheckAsync(plan.Template.Content, ct);
        MarketingTestPlan? test = null;
        if (mailing.TestKind is not null)
        {
            var reachable = (await repo.CountAudienceAsync(plan.Rules, plan.Category.Id, ct)).Reachable;
            (var testChecks, test) = await MarketingMailingTests.PlanAsync(mailing, plan.Template, tracking, reachable, checks, templates, composer, ct);
            checks = [.. checks, .. testChecks];
        }
        if (checks.FirstOrDefault(c => c.Severity == "error") is { } problem) return MarketingApi.BadRequest(problem.Message);
        if (test is not null && test.TemplateVersion != req.TestTemplateVersion)
            return Results.Conflict(new { error = "The template of version B changed since you checked it. Look at it again before you send.", code = "template_changed" });
        foreach (var queueId in plan.Template.Content.Design.Blocks.Concat(test?.Content.Design.Blocks ?? []).Where(b => b.Type == MarketingBlockTypes.Ticket).Select(b => b.QueueId!.Value).Distinct())
            if (!await queues.HasQueueAccessAsync(ActorContext.GetUserId(http), ActorContext.GetRole(http), queueId, ct))
                return Results.Conflict(new { error = "A ticket button uses a queue you have no access to. Choose another queue in the template.", code = "queue_access" });
        var (senderError, code, sender) = await composer.GetSenderAsync(ct);
        if (sender is null) return Results.Conflict(new { error = senderError, code });

        DateTime? scheduled = null;
        if (req.ScheduledUtc is { } at)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            scheduled = DateTime.SpecifyKind(at.Kind == DateTimeKind.Local ? at.ToUniversalTime() : at, DateTimeKind.Utc);
            var maxDays = await settings.GetOrAsync<int>(SettingKeys.Marketing.MaxScheduleDays, 90, ct);
            if (scheduled <= now) return MarketingApi.BadRequest("Choose a moment in the future.");
            if (scheduled > now.AddDays(maxDays)) return MarketingApi.BadRequest($"Schedule at most {maxDays} days ahead.");
        }

        var threshold = await settings.GetOrAsync<int>(SettingKeys.Marketing.ConfirmThreshold, 500, ct);
        var (result, recipients) = await repo.ConfirmAsync(id, plan.Template.Content, plan.AudienceLabel, plan.Rules,
            tracking, scheduled, req.Confirmed ? req.Recipients ?? 0 : 0, threshold, ActorContext.GetUserId(http), ct,
            test is null ? null : new MarketingFrozenTest(test.Content, mailing.TestPercent));
        switch (result)
        {
            case MarketingConfirmResult.NotDraft:
                return MarketingApi.Map(MarketingWriteResult.InUse, "mailing", "This mailing was already started.");
            case MarketingConfirmResult.Empty:
                return MarketingApi.BadRequest("Nobody in this audience can get this mail.");
            case MarketingConfirmResult.CountChanged:
                return Results.Conflict(new { error = $"This mailing goes to {recipients} recipients. Confirm that number to send it.", code = "confirm_count", recipients });
        }
        await MarketingApi.AuditAsync(audit, http, "marketing.mailing.confirmed", id.ToString(),
            new { mailing.Name, recipients, scheduledUtc = scheduled, audience = plan.AudienceLabel, category = plan.Category.Name, test = test is null ? null : mailing.TestKind }, ct);
        signal.Wake();
        return Results.Ok(new { recipients });
    }

    private static async Task<IResult> Preview(Guid id, [FromQuery] string? version, IMarketingMailingRepository repo, IMarketingTemplateRepository templates,
        IMarketingComposer composer, CancellationToken ct)
    {
        if (await repo.GetAsync(id, ct) is not { } mailing) return Results.NotFound();
        var versionB = version == "B";
        var content = await repo.GetContentAsync(id, versionB, ct);
        if (content is null && mailing is { State: MarketingMailingStates.Draft, TemplateId: { } t } && await templates.GetAsync(t, ct) is { } template)
            content = versionB ? (await MarketingMailingTests.VersionBAsync(mailing, template, templates, ct)).Plan?.Content : template.Content;
        return content is null ? Results.NotFound() : Results.Ok(await composer.PreviewAsync(content, MarketingRecipient.Sample, ct));
    }

    private static async Task<IResult> Recipients(Guid id, [FromQuery] string? filter, [FromQuery] string? q, [FromQuery] int? page,
        IMarketingMailingRepository repo, CancellationToken ct)
    {
        if (q is { Length: > 200 }) return MarketingApi.BadRequest("The search text is too long.");
        if (filter is not null && !Filters.Contains(filter)) return MarketingApi.BadRequest("Unknown filter.");
        const int size = 50;
        var current = Math.Clamp(page ?? 1, 1, 100_000);
        var (items, total) = await repo.ListRecipientsAsync(id, filter ?? "all", q, current, size, ct);
        return Results.Ok(new { items, total, page = current, pageSize = size });
    }

    private static async Task<IResult> ChangeAsync(Guid id, HttpContext http, IAuditLogger audit, string what, Task<bool> change, CancellationToken ct)
    {
        if (!await change) return Results.Conflict(new { error = "This mailing changed in the meantime. Refresh the page.", code = "state_changed" });
        await MarketingApi.AuditAsync(audit, http, "marketing.mailing." + what, id.ToString(), null, ct);
        return Results.NoContent();
    }

    /// What the page shows above everything: why nothing goes out, and what waits.
    private static async Task<IResult> Status(IMarketingSendService sender, IMarketingMailingRepository repo, IMarketingInboxRepository inbox,
        ISettingsService settings, CancellationToken ct)
    {
        var gate = await sender.GetGateAsync(ct);
        var (polled, error) = await inbox.GetInboxStatusAsync(ct);
        return Results.Ok(new
        {
            holdUntilUtc = gate.HoldUntilUtc,
            holdReason = gate.HoldReason,
            dailyLimitUntilUtc = gate.DailyLimitUntilUtc,
            review = await inbox.CountReviewAsync(ct),
            paused = (await repo.ListAsync(ct)).Count(m => m is { State: MarketingMailingStates.Paused, PausedCode: not MarketingPauseCodes.User }),
            inboxPolledUtc = polled,
            inboxError = error,
            replyQueueSet = !string.IsNullOrWhiteSpace(await settings.GetOrAsync<string?>(SettingKeys.Marketing.ReplyQueueId, null, ct)),
        });
    }

    private static IResult Handled() => Results.Conflict(new { error = "Someone else just handled this one.", code = "already_handled" });

    private static async Task<IResult> CreateTicket(Guid id, HttpContext http, IMarketingInboxService inbox, IAuditLogger audit, CancellationToken ct)
    {
        var (result, ticketId) = await inbox.CreateTicketAsync(id, ActorContext.GetUserId(http), ct);
        switch (result)
        {
            case MarketingReviewTicketResult.Ok:
                await MarketingApi.AuditAsync(audit, http, "marketing.review.ticket_created", id.ToString(), new { ticketId }, ct);
                return Results.Ok(new { ticketId });
            case MarketingReviewTicketResult.Gone:
                return Handled();
            case MarketingReviewTicketResult.NoQueue:
                return Results.Conflict(new { error = "No queue is set for answers. An administrator can do that under Settings → Mail → Marketing.", code = "no_queue" });
            case MarketingReviewTicketResult.Automatic:
                return Results.Conflict(new { error = "This is an automatic mail. It never becomes a ticket.", code = "automatic" });
            default:
                return Results.Json(new { error = "The ticket could not be created. The mail may have been removed from the mailbox.", code = "failed" },
                    statusCode: StatusCodes.Status502BadGateway);
        }
    }
}
