using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Graph.Models.ODataErrors;
using Servicedesk.Infrastructure.Audit;
using Servicedesk.Infrastructure.KnowledgeBase;
using Servicedesk.Infrastructure.Mail.Graph;
using Servicedesk.Infrastructure.Mail.Ingest;
using Servicedesk.Infrastructure.Persistence.Taxonomy;
using Servicedesk.Infrastructure.Realtime;
using Servicedesk.Infrastructure.Settings;

namespace Servicedesk.Infrastructure.Marketing;

public enum MarketingReviewTicketResult { Ok, Gone, NoQueue, Automatic, Failed }

public interface IMarketingInboxService
{
    /// Reads what is new in the marketing mailbox.
    Task PollAsync(CancellationToken ct);
    Task<(MarketingReviewTicketResult Result, Guid? TicketId)> CreateTicketAsync(Guid reviewId, Guid userId, CancellationToken ct);
}

/// What arrives in the marketing mailbox:
/// an undeliverable report blocks the address (only for a mail we really sent,
/// found by its Message-ID) and can pause the mailing; an automatic reply is
/// only noted with the recipient and never creates a contact or ticket; a
/// real answer goes through the normal mail intake and becomes a ticket, an
/// unknown sender included. Anything doubtful waits for a person.
public sealed class MarketingInboxService : IMarketingInboxService
{
    private const int MaxRawBytes = 1024 * 1024;

    private readonly IMarketingInboxRepository _inbox;
    private readonly IMarketingMailingRepository _mailings;
    private readonly IMarketingOptOutRepository _optOuts;
    private readonly IMarketingSignupRepository _signups;
    private readonly IMarketingComposer _composer;
    private readonly IGraphMailClient _graph;
    private readonly IMailIngestService _ingest;
    private readonly ITaxonomyRepository _taxonomy;
    private readonly ITicketListNotifier _tickets;
    private readonly ISettingsService _settings;
    private readonly IAuditLogger _audit;
    private readonly ILogger<MarketingInboxService> _logger;

    public MarketingInboxService(IMarketingInboxRepository inbox, IMarketingMailingRepository mailings, IMarketingOptOutRepository optOuts,
        IMarketingSignupRepository signups, IMarketingComposer composer, IGraphMailClient graph, IMailIngestService ingest, ITaxonomyRepository taxonomy,
        ITicketListNotifier tickets, ISettingsService settings, IAuditLogger audit, ILogger<MarketingInboxService> logger)
    {
        _inbox = inbox;
        _mailings = mailings;
        _optOuts = optOuts;
        _signups = signups;
        _composer = composer;
        _graph = graph;
        _ingest = ingest;
        _taxonomy = taxonomy;
        _tickets = tickets;
        _settings = settings;
        _audit = audit;
        _logger = logger;
    }

    public async Task PollAsync(CancellationToken ct)
    {
        if (!await _settings.GetOrAsync<bool>(SettingKeys.Marketing.ProcessReplies, true, ct)) return;
        // Also refuses a mailbox a queue reads: its mail belongs to the queue.
        if ((await _composer.GetSenderAsync(ct)).Sender is not { } sender) return;

        var cursor = await _inbox.GetCursorAsync(sender.Mailbox, ct);
        try
        {
            var page = await _graph.ListInboxDeltaAsync(sender.Mailbox, "inbox", cursor.DeltaLink, 50, ct);
            foreach (var mail in page.Messages.Where(m => m.ReceivedUtc is null || m.ReceivedUtc.Value.UtcDateTime >= cursor.SinceUtc))
                await ProcessSafelyAsync(sender.Mailbox, mail, ct);
            await _inbox.SaveCursorAsync(page.DeltaLink ?? cursor.DeltaLink, "", ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Reading the marketing mailbox failed.");
            // 410: Microsoft dropped the cursor. Start over; known mails are skipped.
            await _inbox.SaveCursorAsync(ex is ODataError { ResponseStatusCode: 410 } ? null : cursor.DeltaLink, ex.Message, ct);
            throw;
        }
    }

    /// One mail that can't be handled must not stop the others, and must not
    /// get lost either: it goes to the review list.
    private async Task ProcessSafelyAsync(string mailbox, GraphMailSummary mail, CancellationToken ct)
    {
        // A delta page also repeats mails that were only marked as read.
        var key = MarketingOutboxRepository.NormalizeId(mail.InternetMessageId ?? "");
        if (key.Length == 0) key = mail.Id;
        if (await _inbox.IsKnownAsync(key, ct)) return;
        if (string.Equals(mail.FromAddress, mailbox, StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            await ProcessAsync(mailbox, key, mail.Id, ct);
        }
        catch (ODataError ex) when (ex.ResponseStatusCode == 404)
        {
            // Deleted or moved by a person in the meantime.
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Marketing mailbox: mail {GraphId} could not be handled.", mail.Id);
            await _inbox.AddAsync(new NewMarketingInbound(key, mail.Id, mailbox, mail.FromAddress ?? "", mail.FromName ?? "", mail.Subject ?? "", "",
                (mail.ReceivedUtc ?? DateTimeOffset.UtcNow).UtcDateTime, MarketingInboundKinds.Review, "This mail could not be handled automatically.", null, null), ct);
        }
    }

    private async Task ProcessAsync(string mailbox, string key, string graphId, CancellationToken ct)
    {
        var msg = await _graph.FetchMessageAsync(mailbox, graphId, ct);
        var automatic = AutoReplyDetector.TryDetect(msg, out _);
        var references = MarketingInboundRules.MessageIds(msg.InReplyTo, msg.References);

        Task SaveAsync(string kind, string reason, Guid? messageId, Guid? ticketId = null)
            => _inbox.AddAsync(new NewMarketingInbound(key, graphId, mailbox, msg.From.Address, msg.From.Name, msg.Subject, Snippet(msg),
                msg.ReceivedUtc.UtcDateTime, kind, reason, messageId, ticketId), ct);

        if (automatic || MarketingInboundRules.IsFromMailServer(msg))
        {
            if (MarketingInboundRules.ReadReport(await ReadRawAsync(mailbox, graphId, ct)) is { } report)
            {
                await HandleReportAsync(report, references, SaveAsync, ct);
                await MarkReadAsync(mailbox, graphId, ct);
                return;
            }
            if (MarketingInboundRules.IsFromMailServer(msg))
            {
                await SaveAsync(MarketingInboundKinds.Review, "A mail server message that could not be read.", (await _inbox.FindByMessageIdsAsync(references, ct))?.MessageId);
                return;
            }
            var about = await _inbox.FindByMessageIdsAsync(references, ct) ?? await _inbox.FindLatestByAddressAsync(msg.From.Address, ct);
            if (about is not null) await _inbox.MarkAutoRepliedAsync(about.MessageId, ct);
            await SaveAsync(MarketingInboundKinds.AutoReply, "", about?.MessageId);
            await MarkReadAsync(mailbox, graphId, ct);
            return;
        }

        if (await _inbox.FindByMessageIdsAsync(references, ct) is not { } match)
        {
            await SaveAsync(MarketingInboundKinds.Review, "Not clearly an answer to a mailing.",
                (await _inbox.FindLatestByAddressAsync(msg.From.Address, ct))?.MessageId);
            return;
        }
        if (MarketingInboundRules.LooksAutomatic(msg.Subject, await _settings.GetOrAsync<string?>(SettingKeys.Marketing.AutoReplyKeywords, null, ct)))
        {
            await SaveAsync(MarketingInboundKinds.Review, "Looks like an automatic reply.", match.MessageId);
            return;
        }
        if (await ReplyQueueAsync(ct) is not { } queueId)
        {
            await _inbox.MarkRepliedAsync(match.MessageId, null, ct);
            await SaveAsync(MarketingInboundKinds.Review, "An answer. No queue is set for answers, so there is no ticket yet.", match.MessageId);
            return;
        }
        var ticketId = await IngestAsync(queueId, mailbox, graphId, ct);
        await _inbox.MarkRepliedAsync(match.MessageId, ticketId, ct);
        await SaveAsync(ticketId is null ? MarketingInboundKinds.Review : MarketingInboundKinds.Reply,
            ticketId is null ? "An answer that could not become a ticket." : "", match.MessageId, ticketId);
        if (ticketId is not null) await MarkReadAsync(mailbox, graphId, ct);
    }

    private async Task HandleReportAsync(MarketingDeliveryReport report, IReadOnlyList<string> references,
        Func<string, string, Guid?, Guid?, Task> save, CancellationToken ct)
    {
        if (!report.Failed)
        {
            await save(MarketingInboundKinds.Ignored, $"Delivery report: {report.Action}.", null, null);
            return;
        }
        // Only the Message-ID of a mail we sent proves the report is about us;
        // anyone can send a fake report with somebody's address in it.
        if (await _inbox.FindByMessageIdsAsync([.. report.MessageIds, .. references], ct) is not { } match)
        {
            // A confirmation mail to a mistyped address: nobody needs to look at it.
            if (await _signups.MarkUndeliverableAsync([.. report.MessageIds, .. references], $"Undeliverable ({report.Status}).", ct))
            {
                if (report.Kind == MarketingBounceKinds.Sender) await StopWhenNeededAsync(report, Guid.Empty, ct);
                await save(MarketingInboundKinds.Bounce, report.Status, null, null);
                return;
            }
            await save(MarketingInboundKinds.Review, $"Undeliverable mail to {report.Recipient} ({report.Status}) that matches no mailing.", null, null);
            return;
        }
        if (await _inbox.MarkBouncedAsync(match.MessageId, report.Kind, report.Status, ct))
        {
            // A forwarded mail fails for another address than the one we mailed.
            if (report.Kind == MarketingBounceKinds.Address
                && string.Equals(report.Recipient, match.Email, StringComparison.OrdinalIgnoreCase)
                && await _optOuts.BlockBouncedAsync(match.Email, $"Undeliverable ({report.Status}).", ct))
                await _audit.LogAsync(new AuditEvent("marketing.address.bounced", "marketing-inbox", "system", match.Email,
                    Payload: new { report.Status, mailingId = match.MailingId }), ct);
            await StopWhenNeededAsync(report, match.MailingId, ct);
        }
        await save(MarketingInboundKinds.Bounce, report.Status, match.MessageId, null);
    }

    private async Task StopWhenNeededAsync(MarketingDeliveryReport report, Guid mailingId, CancellationToken ct)
    {
        if (report.Kind == MarketingBounceKinds.Sender)
        {
            await MarketingAutoPause.PauseAsync(_mailings, _audit, _logger, null, MarketingPauseCodes.SenderBlocked,
                $"Microsoft 365 no longer sends mail from the marketing mailbox ({report.Status}). Check the mailbox in the Microsoft 365 admin center before you resume.", ct);
            return;
        }
        var percent = await _settings.GetOrAsync<int>(SettingKeys.Marketing.BounceStopPercent, 10, ct);
        var minimum = await _settings.GetOrAsync<int>(SettingKeys.Marketing.BounceStopMinimum, 10, ct);
        var (sent, bounced) = await _inbox.CountBouncesAsync(mailingId, ct);
        if (bounced >= minimum && bounced * 100L >= (long)percent * sent)
            await MarketingAutoPause.PauseAsync(_mailings, _audit, _logger, [mailingId], MarketingPauseCodes.Bounces,
                $"{bounced} of {sent} mails could not be delivered. Check where these addresses come from before you resume.", ct);
    }

    // ---- tickets ------------------------------------------------------------------

    public async Task<(MarketingReviewTicketResult Result, Guid? TicketId)> CreateTicketAsync(Guid reviewId, Guid userId, CancellationToken ct)
    {
        if (await ReplyQueueAsync(ct) is not { } queueId) return (MarketingReviewTicketResult.NoQueue, null);
        if (await _inbox.TakeReviewAsync(reviewId, userId, ct) is not { } item) return (MarketingReviewTicketResult.Gone, null);
        Guid? ticketId = null;
        var automatic = false;
        try
        {
            // An automatic mail never creates a contact or ticket, not by hand either.
            automatic = AutoReplyDetector.TryDetect(await _graph.FetchMessageAsync(item.Mailbox, item.GraphMessageId, ct), out _);
            if (!automatic) ticketId = await IngestAsync(queueId, item.Mailbox, item.GraphMessageId, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Marketing review item {ReviewId} could not become a ticket.", reviewId);
        }
        if (ticketId is not { } id)
        {
            await _inbox.ReopenReviewAsync(reviewId, CancellationToken.None);
            return (automatic ? MarketingReviewTicketResult.Automatic : MarketingReviewTicketResult.Failed, null);
        }
        await _inbox.SetReviewTicketAsync(reviewId, id, ct);
        if (item.MessageId is { } messageId) await _inbox.MarkRepliedAsync(messageId, id, ct);
        return (MarketingReviewTicketResult.Ok, id);
    }

    /// The same intake as every other mail: contact, company rules,
    /// attachments, SLA and triggers. Null when no ticket came out of it.
    private async Task<Guid?> IngestAsync(Guid queueId, string mailbox, string graphId, CancellationToken ct)
    {
        var result = await _ingest.IngestAsync(queueId, mailbox, graphId, ct);
        if (result.TicketId is not { } ticketId)
        {
            _logger.LogWarning("Marketing answer did not become a ticket: {Outcome} {Reason}", result.Outcome, result.Reason);
            return null;
        }
        await _tickets.NotifyUpdatedAsync(ticketId, ct);
        return ticketId;
    }

    private async Task<Guid?> ReplyQueueAsync(CancellationToken ct)
        => Guid.TryParse(await _settings.GetOrAsync<string?>(SettingKeys.Marketing.ReplyQueueId, null, ct), out var id)
           && await _taxonomy.GetQueueAsync(id, ct) is { IsActive: true } ? id : null;

    private async Task<string> ReadRawAsync(string mailbox, string graphId, CancellationToken ct)
    {
        await using var stream = await _graph.FetchRawMessageAsync(mailbox, graphId, ct);
        var buffer = new byte[MaxRawBytes];
        var read = await stream.ReadAtLeastAsync(buffer, MaxRawBytes, throwOnEndOfStream: false, ct);
        return Encoding.Latin1.GetString(buffer, 0, read).Replace("\r\n", "\n");
    }

    private async Task MarkReadAsync(string mailbox, string graphId, CancellationToken ct)
    {
        try { await _graph.MarkAsReadAsync(mailbox, graphId, ct); }
        catch (Exception ex) when (!ct.IsCancellationRequested) { _logger.LogDebug(ex, "Mark as read failed in the marketing mailbox."); }
    }

    private static string Snippet(GraphFullMessage msg)
        => (string.IsNullOrWhiteSpace(msg.BodyText) ? KbBodyStripper.HtmlToText(msg.BodyHtml) : msg.BodyText).Trim();
}
