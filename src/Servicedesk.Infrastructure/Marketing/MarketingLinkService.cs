using System.Net;
using Microsoft.Extensions.Logging;
using Npgsql;
using Servicedesk.Domain.Taxonomy;
using Servicedesk.Infrastructure.Mail.Ingest;
using Servicedesk.Infrastructure.Persistence.Taxonomy;
using Servicedesk.Infrastructure.Security;
using Servicedesk.Infrastructure.Settings;
using Servicedesk.Infrastructure.Tickets;

namespace Servicedesk.Infrastructure.Marketing;

/// What the page behind a ticket button shows. A whitelist.
public sealed record MarketingTicketPage(string SenderName, string Email, string Title, string Note, long? TicketNumber);

public enum MarketingTicketResult { Ok, NotFound, Busy, Unavailable }

public interface IMarketingLinkService
{
    Task RecordOpenAsync(string token, CancellationToken ct);
    /// Where the link leads, or null when the link isn't ours.
    Task<string?> FollowAsync(string token, string key, CancellationToken ct);
    Task<MarketingTicketPage?> GetTicketPageAsync(string token, string blockId, CancellationToken ct);
    /// Makes the ticket, once per recipient and button.
    Task<(MarketingTicketResult Result, MarketingTicketPage? Page)> RequestTicketAsync(string token, string blockId, string message, CancellationToken ct);
}

/// The links in a sent mail. Opening one only counts it: mail scanners open
/// every link. A ticket needs the confirmation on the page, and is then made
/// like one from mail: the known contact, or a new one under the normal
/// unknown-sender rules; never a new company.
public sealed class MarketingLinkService : IMarketingLinkService
{
    public const string TicketTypeCode = "marketing";

    private readonly IMarketingTrackingRepository _tracking;
    private readonly IContactLookupService _contacts;
    private readonly ISystemTicketCreator _tickets;
    private readonly ITaxonomyRepository _taxonomy;
    private readonly ISettingsService _settings;
    private readonly ILogger<MarketingLinkService> _logger;

    public MarketingLinkService(IMarketingTrackingRepository tracking, IContactLookupService contacts, ISystemTicketCreator tickets,
        ITaxonomyRepository taxonomy, ISettingsService settings, ILogger<MarketingLinkService> logger)
    {
        _tracking = tracking;
        _contacts = contacts;
        _tickets = tickets;
        _taxonomy = taxonomy;
        _settings = settings;
        _logger = logger;
    }

    public async Task RecordOpenAsync(string token, CancellationToken ct)
    {
        if (LinkTokenCodec.HashForLookup(token) is { } hash) await _tracking.RecordOpenAsync(hash, await ScannerSecondsAsync(ct), ct);
    }

    public async Task<string?> FollowAsync(string token, string key, CancellationToken ct)
    {
        if (await FindAsync(token, ct) is not var (msg, design) || MarketingMailLinks.Find(design, key) is not { } link) return null;
        try
        {
            await _tracking.RecordClickAsync(msg.MessageId, link.Target, await ScannerSecondsAsync(ct), ct);
        }
        catch (NpgsqlException ex)
        {
            // Counting must never stand between a reader and the page.
            _logger.LogWarning(ex, "A click in marketing message {MessageId} was not counted.", msg.MessageId);
        }
        return link.BlockId is { } blockId ? MarketingMailLinks.TicketPage(token, blockId) : link.Target;
    }

    public async Task<MarketingTicketPage?> GetTicketPageAsync(string token, string blockId, CancellationToken ct)
        => await FindButtonAsync(token, blockId, ct) is var (msg, block) ? await PageAsync(msg, block, ct) : null;

    public async Task<(MarketingTicketResult Result, MarketingTicketPage? Page)> RequestTicketAsync(
        string token, string blockId, string message, CancellationToken ct)
    {
        if (await FindButtonAsync(token, blockId, ct) is not var (msg, block)) return (MarketingTicketResult.NotFound, null);
        if (!await _tracking.ClaimTicketAsync(msg.MessageId, blockId, ct))
        {
            var page = await PageAsync(msg, block, ct);
            return (page.TicketNumber is null ? MarketingTicketResult.Busy : MarketingTicketResult.Ok, page);
        }
        Guid? ticketId = null;
        try
        {
            if (await QueueAsync(block, ct) is { } queueId)
            {
                var contact = await _contacts.EnsureByEmailAsync(msg.Email, $"{msg.FirstName} {msg.LastName}".Trim(), ct);
                var company = await _contacts.ResolveCompanyForNewTicketAsync(contact.Id, ct);
                var button = MarketingPlaceholders.Fill(block.Text ?? "", msg.Recipient);
                var ticket = await _tickets.CreateAsync(new NewSystemTicket(
                    string.IsNullOrEmpty(block.Title) ? button : MarketingPlaceholders.Fill(block.Title, msg.Recipient),
                    Body(message, button, MarketingPlaceholders.Fill(msg.Subject, msg.Recipient)),
                    contact.Id, company.CompanyId, queueId, TicketTypeId: await TicketTypeAsync(ct), CompanyResolution: company), "marketing", ct);
                ticketId = ticket?.Id;
            }
            if (ticketId is { } id) await _tracking.SetTicketAsync(msg.MessageId, blockId, id, CancellationToken.None);
            else _logger.LogWarning("A marketing ticket button made no ticket: no active queue, status or priority.");
        }
        finally
        {
            if (ticketId is null) await _tracking.ReleaseTicketAsync(msg.MessageId, blockId, CancellationToken.None);
        }
        return ticketId is null ? (MarketingTicketResult.Unavailable, null) : (MarketingTicketResult.Ok, await PageAsync(msg, block, ct));
    }

    private static string Body(string message, string button, string subject)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        var lines = message.Trim().Length == 0 ? "" : $"<p>{E(message.Trim()).ReplaceLineEndings("<br>")}</p>";
        return $"{lines}<p>Requested with the button \"{E(button)}\" in the mail \"{E(subject)}\".</p>";
    }

    private async Task<(MarketingLinkedMessage, MarketingDesign)?> FindAsync(string token, CancellationToken ct)
        => LinkTokenCodec.HashForLookup(token) is { } hash && await _tracking.FindAsync(hash, ct) is { } msg
            ? (msg, MarketingMailingRepository.ReadContent("", "", null, msg.Design).Design) : null;

    private async Task<(MarketingLinkedMessage, MarketingBlock)?> FindButtonAsync(string token, string blockId, CancellationToken ct)
        => await FindAsync(token, ct) is var (msg, design)
           && design.Blocks.FirstOrDefault(b => b.Type == MarketingBlockTypes.Ticket && b.Id == blockId) is { } block ? (msg, block) : null;

    private async Task<MarketingTicketPage> PageAsync(MarketingLinkedMessage msg, MarketingBlock block, CancellationToken ct)
        => new((await _settings.GetOrAsync<string?>(SettingKeys.Marketing.SenderName, null, ct))?.Trim() ?? "", MarketingEmail.Mask(msg.Email),
            MarketingPlaceholders.Fill(block.Text ?? "", msg.Recipient), MarketingPlaceholders.Fill(block.Note ?? "", msg.Recipient),
            await _tracking.GetTicketNumberAsync(msg.MessageId, block.Id, ct));

    /// The queue of the button; when it was closed since, the queue for answers.
    private async Task<Guid?> QueueAsync(MarketingBlock block, CancellationToken ct)
    {
        if (block.QueueId is { } id && await _taxonomy.GetQueueAsync(id, ct) is { IsActive: true }) return id;
        return Guid.TryParse(await _settings.GetOrAsync<string?>(SettingKeys.Marketing.ReplyQueueId, null, ct), out var reply)
            && await _taxonomy.GetQueueAsync(reply, ct) is { IsActive: true } ? reply : null;
    }

    /// The ticket type Marketing is made with the first request, so installs
    /// that never use this don't get an extra type. Switched off = default type.
    private async Task<Guid?> TicketTypeAsync(CancellationToken ct)
    {
        if (await _taxonomy.GetTicketTypeByCodeAsync(TicketTypeCode, ct) is not { } type)
        {
            try
            {
                type = await _taxonomy.CreateTicketTypeAsync(new TicketType(Guid.Empty, TicketTypeCode, "Marketing",
                    "A request from a marketing mail", "megaphone", "#0f766e", 40, true, false, default, default), ct);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                type = await _taxonomy.GetTicketTypeByCodeAsync(TicketTypeCode, ct);
            }
        }
        return type is { IsActive: true } ? type.Id : null;
    }

    private async Task<int> ScannerSecondsAsync(CancellationToken ct)
        => Math.Clamp(await _settings.GetOrAsync<int>(SettingKeys.Marketing.ScannerSeconds, 30, ct), 0, 600);
}
