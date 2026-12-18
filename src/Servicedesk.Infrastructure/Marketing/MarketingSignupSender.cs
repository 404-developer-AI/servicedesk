using Microsoft.Extensions.Logging;
using Servicedesk.Infrastructure.Audit;
using Servicedesk.Infrastructure.Mail.Graph;
using Servicedesk.Infrastructure.Security;
using Servicedesk.Infrastructure.Settings;

namespace Servicedesk.Infrastructure.Marketing;

public interface IMarketingSignupSender
{
    /// Handles at most one waiting confirmation mail; null when there is none
    /// or the sender is not set up.
    Task<TimeSpan?> SendNextAsync(CancellationToken ct);
    Task HousekeepAsync(string? mailbox, CancellationToken ct);
}

/// The confirmation mails of sign-up forms. Called by the one send worker
/// before the mailings (someone is waiting for this mail), so the pace, the
/// daily maximum and the hold of the mailbox count for both together.
public sealed class MarketingSignupSender : IMarketingSignupSender
{
    public const string ConfirmPagePath = "/subscribe/confirm/";
    private const int MaxAttempts = 10;

    private readonly IMarketingSignupRepository _signups;
    private readonly IMarketingOutboxRepository _outbox;
    private readonly IMarketingMailingRepository _mailings;
    private readonly IMarketingComposer _composer;
    private readonly IGraphMimeSender _graph;
    private readonly ISettingsService _settings;
    private readonly IAuditLogger _audit;
    private readonly ILogger<MarketingSignupSender> _logger;

    public MarketingSignupSender(IMarketingSignupRepository signups, IMarketingOutboxRepository outbox, IMarketingMailingRepository mailings,
        IMarketingComposer composer, IGraphMimeSender graph, ISettingsService settings, IAuditLogger audit, ILogger<MarketingSignupSender> logger)
    {
        _signups = signups;
        _outbox = outbox;
        _mailings = mailings;
        _composer = composer;
        _graph = graph;
        _settings = settings;
        _audit = audit;
        _logger = logger;
    }

    /// How long the link in a confirmation mail works.
    public static async Task<int> LinkDaysAsync(ISettingsService settings, CancellationToken ct)
        => Math.Clamp(await settings.GetOrAsync<int>(SettingKeys.Marketing.SignupLinkDays, 14, ct), 1, 90);

    public async Task<TimeSpan?> SendNextAsync(CancellationToken ct)
    {
        // Until the sender is set up the sign-ups simply wait.
        if ((await _composer.GetSenderAsync(ct)).Sender is not { } sender || await _signups.ClaimNextAsync(ct) is not { } signup) return null;
        var (token, hash) = LinkTokenCodec.MintOnce();
        byte[] mime;
        GraphMimeDraft draft;
        try
        {
            mime = await _composer.ComposeSignupAsync(signup.Texts, sender, signup.Email, sender.BaseUrl + ConfirmPagePath + token, ct);
            draft = await _graph.CreateDraftAsync(sender.Mailbox, mime, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            return await NotSentAsync(signup, ex, ct);
        }
        await _signups.SaveDraftAsync(signup.Id, draft.Id, draft.InternetMessageId, hash, ct);
        try
        {
            await _graph.SendDraftAsync(sender.Mailbox, draft.Id, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            if (MarketingSendErrors.ProvesNotSent(ex))
            {
                await _graph.DeleteDraftAsync(sender.Mailbox, draft.Id);
                return await NotSentAsync(signup, ex, ct);
            }
            // The mail may be out. The row stays Sending; HousekeepAsync looks it up.
            _logger.LogWarning(ex, "Marketing sign-up {SignupId}: no clear answer on sending; it will be looked up.", signup.Id);
            return await HoldAsync(null, "Microsoft 365 gave no clear answer.", ct);
        }
        // Not cancellable: the mail is out, so that must be stored.
        await _signups.MarkSentAsync(signup.Id, CancellationToken.None);
        return MarketingPacer.DelayAfter(mime.Length, await _settings.GetOrAsync<int>(SettingKeys.Marketing.SendRatePerMinute, 20, ct));
    }

    private async Task<TimeSpan?> NotSentAsync(ClaimedMarketingSignup signup, Exception ex, CancellationToken ct)
    {
        var error = MarketingSendErrors.Classify(ex);
        _logger.LogWarning(ex, "The confirmation mail of marketing sign-up {SignupId} was not sent ({Kind}).", signup.Id, error.Kind);
        if (error.Kind == MarketingSendErrorKind.MailRefused || signup.Attempts >= MaxAttempts)
        {
            await _signups.MarkFailedAsync(signup.Id, ex.Message, ct);
            return TimeSpan.FromSeconds(3);
        }
        await _signups.RequeueAsync(signup.Id, ex.Message, ct);
        if (error.Kind != MarketingSendErrorKind.SenderRefused)
            return await HoldAsync(error.RetryAfter, error.Kind == MarketingSendErrorKind.Throttled
                ? "Microsoft 365 asked to slow down." : "Microsoft 365 can't be reached.", ct);
        await MarketingAutoPause.PauseAsync(_mailings, _audit, _logger, null, MarketingPauseCodes.SenderBlocked,
            "Microsoft 365 refuses to send from the marketing mailbox: " + ex.Message, ct);
        return await HoldAsync(TimeSpan.FromMinutes(30), "Microsoft 365 refuses to send from the marketing mailbox.", ct);
    }

    /// Zero, not null: the worker asks again and then sees the hold.
    private async Task<TimeSpan?> HoldAsync(TimeSpan? duration, string reason, CancellationToken ct)
    {
        await _outbox.HoldAsync(duration, reason, ct);
        return TimeSpan.Zero;
    }

    public async Task HousekeepAsync(string? mailbox, CancellationToken ct)
    {
        foreach (var (id, graphId) in await _signups.ListInterruptedAsync(MarketingSendService.InterruptedAfter, ct))
        {
            if (graphId is null)
            {
                await _signups.RequeueAsync(id, "", ct);
                continue;
            }
            if (mailbox is null) continue;
            GraphDraftState found;
            try { found = await _graph.FindDraftAsync(mailbox, graphId, ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Marketing sign-up {SignupId} could not be looked up; trying again later.", id);
                break;
            }
            switch (found)
            {
                case GraphDraftState.Sent:
                    await _signups.MarkSentAsync(id, ct);
                    break;
                case GraphDraftState.Draft:
                    await _graph.DeleteDraftAsync(mailbox, graphId);
                    await _signups.RequeueAsync(id, "", ct);
                    break;
                default:
                    await _signups.MarkFailedAsync(id, "Sending was interrupted and the mail is no longer in the mailbox.", ct);
                    break;
            }
        }
        await _signups.PurgeAsync(await LinkDaysAsync(_settings, ct), ct);
    }
}
