using Microsoft.Extensions.Logging;
using Servicedesk.Infrastructure.Audit;
using Servicedesk.Infrastructure.Mail.Graph;
using Servicedesk.Infrastructure.Security;
using Servicedesk.Infrastructure.Settings;

namespace Servicedesk.Infrastructure.Marketing;

public interface IMarketingSendService
{
    /// Handles at most one due mail. Returns how long to wait before the
    /// next one, or null when there is nothing to do now.
    Task<TimeSpan?> SendNextAsync(CancellationToken ct);
    /// Looks up interrupted sends, decides A/B tests and completes finished mailings.
    Task HousekeepAsync(CancellationToken ct);
    Task<MarketingSendGate> GetGateAsync(CancellationToken ct);
}

/// Sends mailings from the marketing mailbox, one mail at a time.
/// Right before each mail the rules are checked as they are now (blocked,
/// unsubscribed, still on the list, the sender still allowed). A mail is never
/// sent twice: the draft's ids are stored before the send call, and an unclear
/// answer is looked up in the mailbox instead of repeated. Trouble with the
/// mailbox holds or pauses everything rather than burning through recipients.
public sealed class MarketingSendService : IMarketingSendService
{
    internal static readonly TimeSpan InterruptedAfter = TimeSpan.FromMinutes(5);
    private const int MaxAttempts = 5;
    private const int MaxFailuresInARow = 5;
    /// Holds in a row without one mail sent: about two hours of trying.
    private const int MaxHoldsInARow = 8;

    private readonly IMarketingOutboxRepository _outbox;
    private readonly IMarketingMailingRepository _mailings;
    private readonly IMarketingTestRepository _tests;
    private readonly IMarketingSignupSender _signups;
    private readonly IMarketingComposer _composer;
    private readonly IGraphMimeSender _graph;
    private readonly ISettingsService _settings;
    private readonly IAuditLogger _audit;
    private readonly ILogger<MarketingSendService> _logger;

    public MarketingSendService(IMarketingOutboxRepository outbox, IMarketingMailingRepository mailings, IMarketingTestRepository tests,
        IMarketingSignupSender signups, IMarketingComposer composer, IGraphMimeSender graph, ISettingsService settings, IAuditLogger audit, ILogger<MarketingSendService> logger)
    {
        _outbox = outbox;
        _mailings = mailings;
        _tests = tests;
        _signups = signups;
        _composer = composer;
        _graph = graph;
        _settings = settings;
        _audit = audit;
        _logger = logger;
    }

    public async Task<MarketingSendGate> GetGateAsync(CancellationToken ct)
        => await _outbox.GetGateAsync(Math.Clamp(await _settings.GetOrAsync<int>(SettingKeys.Marketing.MaxPerDay, 2000, ct), 1, 9000), ct);

    public async Task<TimeSpan?> SendNextAsync(CancellationToken ct)
    {
        var gate = await GetGateAsync(ct);
        if (gate.HoldUntilUtc is not null || gate.DailyLimitUntilUtc is not null) return null;
        if (await _signups.SendNextAsync(ct) is { } wait) return wait;
        if (await _outbox.ClaimNextAsync(ct) is not { } msg) return null;

        if (!msg.SenderAllowed)
            return await StopAsync(msg, all: false, MarketingPauseCodes.SenderNotAllowed,
                "The person who started this mailing can no longer use Marketing. Someone else can resume it.", ct);
        if (!msg.Reachable)
        {
            await _outbox.MarkSkippedAsync(msg.Id, !msg.OnList ? MarketingSkipReasons.Removed
                : msg.Blocked ? MarketingSkipReasons.Blocked : MarketingSkipReasons.OptedOut, ct);
            return TimeSpan.Zero;
        }
        var (setupError, _, sender) = await _composer.GetSenderAsync(ct);
        if (sender is null) return await StopAsync(msg, all: true, MarketingPauseCodes.Setup, setupError!, ct);

        byte[] mime;
        byte[]? tokenHash = null;
        GraphMimeDraft draft;
        try
        {
            var content = MarketingMailingRepository.ReadContent(msg.Subject, msg.Preheader, msg.CategoryId, msg.Design);
            var tracking = new MarketingTracking(msg.TrackOpens, msg.TrackClicks);
            string? token = null;
            if (MarketingMailLinks.NeedsToken(content.Design, tracking)) (token, tokenHash) = LinkTokenCodec.MintOnce();
            mime = await _composer.ComposeAsync(content, sender, new MarketingRecipient(msg.Email, msg.FirstName, msg.LastName, msg.CompanyName), "",
                new MarketingMailLinks(sender.BaseUrl, token, tracking), ct);
            draft = await _graph.CreateDraftAsync(sender.Mailbox, mime, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            return await HandleNotSentAsync(msg, ex, ct);
        }

        await _outbox.SaveDraftAsync(msg.Id, draft.Id, draft.InternetMessageId, tokenHash, ct);
        try
        {
            await _graph.SendDraftAsync(sender.Mailbox, draft.Id, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            if (MarketingSendErrors.ProvesNotSent(ex))
            {
                await _graph.DeleteDraftAsync(sender.Mailbox, draft.Id);
                return await HandleNotSentAsync(msg, ex, ct);
            }
            // The mail may be out. The row stays Sending; HousekeepAsync looks it up.
            _logger.LogWarning(ex, "Marketing message {MessageId}: no clear answer on sending; it will be looked up.", msg.Id);
            await HoldAsync(null, "Microsoft 365 gave no clear answer.", ct);
            return null;
        }
        // Not cancellable: the mail is out, so that must be stored.
        await _outbox.MarkSentAsync(msg.Id, CancellationToken.None);
        return MarketingPacer.DelayAfter(mime.Length, await _settings.GetOrAsync<int>(SettingKeys.Marketing.SendRatePerMinute, 20, ct));
    }

    private async Task<TimeSpan?> HandleNotSentAsync(ClaimedMarketingMessage msg, Exception ex, CancellationToken ct)
    {
        var error = MarketingSendErrors.Classify(ex);
        _logger.LogWarning(ex, "Marketing message {MessageId} was not sent ({Kind}).", msg.Id, error.Kind);
        switch (error.Kind)
        {
            case MarketingSendErrorKind.Throttled:
                await _outbox.RequeueAsync(msg.Id, ex.Message, countAttempt: false, ct);
                await HoldAsync(error.RetryAfter, "Microsoft 365 asked to slow down.", ct);
                return null;
            case MarketingSendErrorKind.Temporary when msg.Attempts < MaxAttempts:
                await _outbox.RequeueAsync(msg.Id, ex.Message, countAttempt: true, ct);
                await HoldAsync(null, "Microsoft 365 can't be reached.", ct);
                return null;
            case MarketingSendErrorKind.SenderRefused:
                return await StopAsync(msg, all: true, MarketingPauseCodes.SenderBlocked, "Microsoft 365 refuses to send from the marketing mailbox: " + ex.Message, ct);
        }
        if (await _outbox.MarkFailedAsync(msg.Id, ex.Message, ct) >= MaxFailuresInARow)
            await PauseAsync([msg.MailingId], MarketingPauseCodes.Failures, $"{MaxFailuresInARow} mails in a row failed. The last error: {ex.Message}", ct);
        return TimeSpan.FromSeconds(3);
    }

    private async Task HoldAsync(TimeSpan? duration, string reason, CancellationToken ct)
    {
        if (await _outbox.HoldAsync(duration, reason, ct) >= MaxHoldsInARow)
            await PauseAsync(null, MarketingPauseCodes.Unreachable, reason + " It kept failing, so the mailing was paused.", ct);
    }

    /// The mail itself goes back in the queue: it is not its fault.
    private async Task<TimeSpan?> StopAsync(ClaimedMarketingMessage msg, bool all, string code, string reason, CancellationToken ct)
    {
        await _outbox.RequeueAsync(msg.Id, "", countAttempt: false, ct);
        await PauseAsync(all ? null : [msg.MailingId], code, reason, ct);
        return TimeSpan.Zero;
    }

    /// Null = every mailing that is going out.
    private Task PauseAsync(Guid[]? ids, string code, string reason, CancellationToken ct)
        => MarketingAutoPause.PauseAsync(_mailings, _audit, _logger, ids, code, reason, ct);

    public async Task HousekeepAsync(CancellationToken ct)
    {
        var mailbox = MarketingEmail.Normalize(await _settings.GetOrAsync<string?>(SettingKeys.Marketing.FromMailbox, null, ct));
        foreach (var row in await _outbox.ListInterruptedAsync(InterruptedAfter, ct))
        {
            if (row.GraphMessageId is not { } graphId)
            {
                await _outbox.RequeueAsync(row.Id, "", countAttempt: true, ct);
                continue;
            }
            if (mailbox is null) continue;
            GraphDraftState found;
            try { found = await _graph.FindDraftAsync(mailbox, graphId, ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Marketing message {MessageId} could not be looked up; trying again later.", row.Id);
                break;
            }
            switch (found)
            {
                case GraphDraftState.Sent:
                    await _outbox.MarkSentAsync(row.Id, ct);
                    break;
                case GraphDraftState.Draft:
                    await _graph.DeleteDraftAsync(mailbox, graphId);
                    await _outbox.RequeueAsync(row.Id, "", countAttempt: true, ct);
                    break;
                default:
                    await _outbox.MarkFailedAsync(row.Id,
                        "Sending was interrupted and the mail is no longer in the mailbox. It may have gone out: check before you send it again.", ct);
                    break;
            }
        }

        await _signups.HousekeepAsync(mailbox, ct);
        foreach (var (id, name, winner) in await _tests.DecideDueAsync(ct))
            await _audit.LogAsync(new AuditEvent("marketing.mailing.test_decided", "marketing-outbox", "system", id.ToString(), Payload: new { name, winner }), ct);
        foreach (var (id, name) in await _mailings.CompleteSettledAsync(ct))
            await _audit.LogAsync(new AuditEvent("marketing.mailing.completed", "marketing-outbox", "system", id.ToString(), Payload: new { name }), ct);
    }
}

/// The emergency stop, shared by the sender and the inbox reader.
internal static class MarketingAutoPause
{
    public static async Task PauseAsync(IMarketingMailingRepository mailings, IAuditLogger audit, ILogger logger,
        Guid[]? ids, string code, string reason, CancellationToken ct)
    {
        var text = reason.Length <= 500 ? reason : reason[..500];
        var paused = new List<Guid>();
        if (ids is null) paused.AddRange(await mailings.PauseAllAsync(code, text, ct));
        else
            foreach (var id in ids)
                if (await mailings.PauseAsync(id, code, text, ct)) paused.Add(id);
        foreach (var id in paused)
        {
            logger.LogWarning("Marketing mailing {MailingId} paused ({Code}): {Reason}", id, code, text);
            await audit.LogAsync(new AuditEvent("marketing.mailing.auto_paused", "marketing-outbox", "system", id.ToString(), Payload: new { code, reason = text }), ct);
        }
    }
}
