using Servicedesk.Infrastructure.Mail.Polling;
using Servicedesk.Infrastructure.Persistence.Taxonomy;
using Servicedesk.Infrastructure.Settings;
using Servicedesk.Infrastructure.Storage;

namespace Servicedesk.Infrastructure.Marketing;

/// Where marketing mail is sent from and where its links point to.
public sealed record MarketingSender(string Mailbox, string Name, string BaseUrl);

/// One remark on a mail. An error stops sending; a warning is advice.
public sealed record MarketingCheck(string Severity, string Message, string? BlockId = null)
{
    public static MarketingCheck Error(string message, string? blockId = null) => new("error", message, blockId);
    public static MarketingCheck Warning(string message, string? blockId = null) => new("warning", message, blockId);
}

public sealed record MarketingPreview(string Subject, string Html, string Text, IReadOnlyList<MarketingCheck> Checks);

/// Turns content into a preview or a ready mail, and checks it. The one place
/// that combines a design with the sender, the footer and the links.
public interface IMarketingComposer
{
    /// The sender, or why marketing mail can't be sent yet.
    Task<(string? Error, string? Code, MarketingSender? Sender)> GetSenderAsync(CancellationToken ct);
    Task<MarketingPreview> PreviewAsync(MarketingContent content, MarketingRecipient recipient, CancellationToken ct);
    Task<IReadOnlyList<MarketingCheck>> CheckAsync(MarketingContent content, CancellationToken ct);
    /// A ready MIME mail with its images inside and, unless the category is a
    /// service category, the unsubscribe link and headers of the address.
    /// <paramref name="links"/> null = a test mail: nothing is measured.
    Task<byte[]> ComposeAsync(MarketingContent content, MarketingSender sender, MarketingRecipient recipient, string subjectPrefix,
        MarketingMailLinks? links, CancellationToken ct);
    /// The confirmation mail of a sign-up form. The address is not on the list
    /// yet, so there is no unsubscribe link and nothing is measured.
    Task<byte[]> ComposeSignupAsync(MarketingFormTexts texts, MarketingSender sender, string email, string confirmUrl, CancellationToken ct);
}

public sealed class MarketingComposer : IMarketingComposer
{
    public const string PreferencesApiPath = "/api/marketing-preferences/";
    public const string PreferencesPagePath = "/mail-preferences/";
    public const string ImageApiPath = "/api/marketing/images/";
    /// Gmail hides the rest of a longer mail, the unsubscribe link included.
    private const int GmailClipBytes = 100_000;

    private readonly ISettingsService _settings;
    private readonly IMarketingTemplateRepository _templates;
    private readonly IMarketingAudienceRepository _audience;
    private readonly IMarketingOptOutRepository _optOuts;
    private readonly IQueueInboundMailboxRepository _inbound;
    private readonly ITaxonomyRepository _taxonomy;
    private readonly IBlobStore _blobs;

    public MarketingComposer(ISettingsService settings, IMarketingTemplateRepository templates, IMarketingAudienceRepository audience,
        IMarketingOptOutRepository optOuts, IQueueInboundMailboxRepository inbound, ITaxonomyRepository taxonomy, IBlobStore blobs)
    {
        _settings = settings;
        _templates = templates;
        _audience = audience;
        _optOuts = optOuts;
        _inbound = inbound;
        _taxonomy = taxonomy;
        _blobs = blobs;
    }

    public async Task<(string? Error, string? Code, MarketingSender? Sender)> GetSenderAsync(CancellationToken ct)
    {
        if (MarketingEmail.Normalize(await TextAsync(SettingKeys.Marketing.FromMailbox, ct)) is not { } from)
            return ("The marketing mailbox is not set. An administrator can do that under Settings → Mail → Marketing.", "no_mailbox", null);
        var baseUrl = (await TextAsync(SettingKeys.App.PublicBaseUrl, ct)).TrimEnd('/');
        if (!baseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return ("Set the public address of this installation (App.PublicBaseUrl, https) first: the unsubscribe link needs it.", "no_base_url", null);

        // Replies and bounces of marketing mail must not become tickets.
        var queueMailboxes = (await _inbound.ListAllMailboxAddressesAsync(ct))
            .Concat((await _taxonomy.ListQueuesAsync(ct)).Select(q => q.OutboundMailboxAddress ?? ""));
        if (queueMailboxes.Any(m => string.Equals(m.Trim(), from, StringComparison.OrdinalIgnoreCase)))
            return ("A ticket queue already uses this mailbox. Choose a separate mailbox for marketing.", "queue_mailbox", null);
        return (null, null, new MarketingSender(from, await TextAsync(SettingKeys.Marketing.SenderName, ct), baseUrl));
    }

    public async Task<MarketingPreview> PreviewAsync(MarketingContent content, MarketingRecipient recipient, CancellationToken ct)
    {
        var images = await _templates.GetImagesAsync(MarketingDesigns.ImageIds(content.Design), ct);
        var known = images.Select(i => i.Id).ToHashSet();
        var category = await CategoryAsync(content, ct);
        var footer = await FooterAsync(category, "#", ct);
        var html = MarketingRenderer.Html(content, recipient, footer, id => known.Contains(id) || MarketingIcons.Has(id) ? $"{ImageApiPath}{id}" : null, preview: true);
        return new MarketingPreview(MarketingPlaceholders.Fill(content.Subject, recipient), html,
            MarketingRenderer.Text(content, recipient, footer), await CheckAsync(content, images, category, footer, ct));
    }

    public async Task<IReadOnlyList<MarketingCheck>> CheckAsync(MarketingContent content, CancellationToken ct)
    {
        var category = await CategoryAsync(content, ct);
        return await CheckAsync(content, await _templates.GetImagesAsync(MarketingDesigns.ImageIds(content.Design), ct),
            category, await FooterAsync(category, "#", ct), ct);
    }

    private async Task<IReadOnlyList<MarketingCheck>> CheckAsync(MarketingContent content, IReadOnlyList<MarketingImage> images,
        MarketingCategory? category, MarketingFooter footer, CancellationToken ct)
    {
        var checks = new List<MarketingCheck>();
        if (content.Subject.Length == 0) checks.Add(MarketingCheck.Error("The mail has no subject."));
        if (content.Preheader.Length == 0)
            checks.Add(MarketingCheck.Warning("No preview text. Mail programs then show the first words of the mail next to the subject."));
        Placeholders(checks, content.Subject, "The subject", null);
        Placeholders(checks, content.Preheader, "The preview text", null);

        var known = images.Select(i => i.Id).ToHashSet();
        foreach (var b in content.Design.Blocks) CheckBlock(checks, b, known);
        foreach (var b in content.Design.Blocks.Where(b => b.Type == MarketingBlockTypes.Ticket))
            if (b.QueueId is not { } queueId) checks.Add(MarketingCheck.Error("A ticket button has no queue.", b.Id));
            else if (await _taxonomy.GetQueueAsync(queueId, ct) is not { IsActive: true })
                checks.Add(MarketingCheck.Error("The queue of a ticket button is no longer in use.", b.Id));
        if (content.Design.Blocks.All(b => b.Type is MarketingBlockTypes.Divider or MarketingBlockTypes.Spacer))
            checks.Add(MarketingCheck.Error("The mail is empty."));

        var maxKb = await _settings.GetOrAsync<int>(SettingKeys.Marketing.MaxImagesKb, 1500, ct);
        var totalKb = images.Sum(i => i.SizeBytes) / 1024;
        if (totalKb > maxKb) checks.Add(MarketingCheck.Error($"The images are {totalKb} KB together. At most {maxKb} KB fits in one mail."));
        if (MarketingRenderer.Html(content, MarketingRecipient.Sample, footer, _ => "cid:x").Length > GmailClipBytes)
            checks.Add(MarketingCheck.Warning("The mail is very long. Gmail cuts it off, and the unsubscribe link with it."));
        if (footer.CompanyText.Length == 0)
            checks.Add(MarketingCheck.Warning("The footer has no company details. Your company name and address belong under every mailing (Settings → Mail → Marketing)."));
        if (category is { IsActive: false }) checks.Add(MarketingCheck.Warning($"The category {category.Name} is no longer in use."));
        if (category is { Kind: MarketingCategoryKinds.Service })
            checks.Add(MarketingCheck.Warning("Service mail has no unsubscribe link. Don't use it for anything that sells or promotes."));
        return checks.OrderBy(c => c.Severity == "error" ? 0 : 1).ToList();
    }

    private static void CheckBlock(List<MarketingCheck> checks, MarketingBlock b, HashSet<Guid> knownImages)
    {
        var words = MarketingHtml.PlainText(b.Html);
        switch (b.Type)
        {
            case MarketingBlockTypes.Heading when string.IsNullOrEmpty(b.Text):
                checks.Add(MarketingCheck.Warning("A heading is empty.", b.Id));
                break;
            case MarketingBlockTypes.Text or MarketingBlockTypes.ImageText when words.Length == 0:
                checks.Add(MarketingCheck.Warning("A text block is empty.", b.Id));
                break;
            case MarketingBlockTypes.Callout when words.Length == 0 && string.IsNullOrEmpty(b.Text):
                checks.Add(MarketingCheck.Warning("A highlighted message is empty.", b.Id));
                break;
            case MarketingBlockTypes.Header when string.IsNullOrEmpty(b.Text) && b.ImageId is null:
                checks.Add(MarketingCheck.Warning("The header has no title and no logo.", b.Id));
                break;
            case MarketingBlockTypes.Facts or MarketingBlockTypes.Steps or MarketingBlockTypes.Columns
                when (b.Items ?? []).All(i => string.IsNullOrEmpty(i.Title) && string.IsNullOrEmpty(i.Text)):
                checks.Add(MarketingCheck.Warning("A block with items is empty.", b.Id));
                break;
            case MarketingBlockTypes.Ticket when string.IsNullOrEmpty(b.Text):
                checks.Add(MarketingCheck.Error("A ticket button has no text.", b.Id));
                break;
            case MarketingBlockTypes.Button:
                if (string.IsNullOrEmpty(b.Text)) checks.Add(MarketingCheck.Error("A button has no text.", b.Id));
                if (string.IsNullOrEmpty(b.Url)) checks.Add(MarketingCheck.Error("A button has no link.", b.Id));
                break;
        }
        // A header may do without a logo.
        if (b.Type is MarketingBlockTypes.Image or MarketingBlockTypes.ImageText || (b.Type == MarketingBlockTypes.Header && b.ImageId is not null))
        {
            if (b.ImageId is not { } imageId || !knownImages.Contains(imageId))
                checks.Add(MarketingCheck.Error("An image block has no image.", b.Id));
            else if (string.IsNullOrEmpty(b.Alt))
                checks.Add(MarketingCheck.Warning("An image has no description. People who don't see images miss it.", b.Id));
        }
        Placeholders(checks, $"{b.Text} {words} {b.Title} {b.Note} {string.Join(' ', (b.Items ?? []).Select(i => $"{i.Title} {i.Text}"))}", "A block", b.Id);
    }

    private static void Placeholders(List<MarketingCheck> checks, string text, string where, string? blockId)
    {
        if (MarketingPlaceholders.HasUnknown(text))
            checks.Add(MarketingCheck.Error($"{where} has a placeholder that can't be filled in. Insert it again from the list.", blockId));
        foreach (var name in MarketingPlaceholders.WithoutFallback(text))
            checks.Add(MarketingCheck.Warning(
                $"{where} uses {{{{{name}}}}} without a text for when it is empty. Write for example {{{{{name}|customer}}}}.", blockId));
    }

    public async Task<byte[]> ComposeAsync(MarketingContent content, MarketingSender sender, MarketingRecipient recipient,
        string subjectPrefix, MarketingMailLinks? links, CancellationToken ct)
    {
        links ??= new MarketingMailLinks(sender.BaseUrl, null, new MarketingTracking(false, false));
        var category = await CategoryAsync(content, ct);
        var token = category?.Kind == MarketingCategoryKinds.Service ? null : await _optOuts.GetOrCreateTokenAsync(recipient.Email, ct);
        var footer = await FooterAsync(category, token is null ? null : sender.BaseUrl + PreferencesPagePath + token, ct);

        var images = new Dictionary<Guid, MarketingMailImage>();
        foreach (var image in await _templates.GetImagesAsync(MarketingDesigns.ImageIds(content.Design), ct))
        {
            await using var stream = await _blobs.OpenReadAsync(image.ContentHash, ct)
                ?? throw new InvalidOperationException($"The file of marketing image {image.Id} is missing.");
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            images[image.Id] = new MarketingMailImage($"{image.Id:N}@marketing", image.MimeType, buffer.ToArray());
        }
        var html = MarketingRenderer.Html(content, recipient, footer, id =>
        {
            // Only the icons this mail shows travel with it.
            if (!images.ContainsKey(id) && MarketingIcons.Read(id) is { } icon)
                images[id] = new MarketingMailImage($"{id:N}@marketing", "image/png", icon);
            return images.TryGetValue(id, out var i) ? "cid:" + i.ContentId : null;
        }, links: links);

        return MarketingMime.Build(new MarketingMail(sender.Mailbox, sender.Name, recipient.Email,
            subjectPrefix + MarketingPlaceholders.Fill(content.Subject, recipient), html,
            MarketingRenderer.Text(content, recipient, footer, links),
            token is null ? null : $"{sender.BaseUrl}{PreferencesApiPath}{token}/one-click", images.Values.ToList()));
    }

    public async Task<byte[]> ComposeSignupAsync(MarketingFormTexts texts, MarketingSender sender, string email, string confirmUrl, CancellationToken ct)
    {
        var content = texts.Mail(confirmUrl);
        var recipient = new MarketingRecipient(email, "", "", "");
        var footer = new MarketingFooter(await TextAsync(SettingKeys.Marketing.FooterText, ct), "", null, texts.MailReason);
        return MarketingMime.Build(new MarketingMail(sender.Mailbox, sender.Name, email, MarketingPlaceholders.Fill(content.Subject, recipient),
            MarketingRenderer.Html(content, recipient, footer, _ => null), MarketingRenderer.Text(content, recipient, footer), null, []));
    }

    private async Task<MarketingCategory?> CategoryAsync(MarketingContent content, CancellationToken ct)
        => content.CategoryId is { } id ? (await _audience.ListCategoriesAsync(ct)).FirstOrDefault(c => c.Id == id) : null;

    private async Task<MarketingFooter> FooterAsync(MarketingCategory? category, string? preferencesUrl, CancellationToken ct)
        => new(await TextAsync(SettingKeys.Marketing.FooterText, ct), await TextAsync(SettingKeys.Marketing.UnsubscribeLinkText, ct),
            category?.Kind == MarketingCategoryKinds.Service ? null : preferencesUrl, await TextAsync(SettingKeys.Marketing.ServiceFooterText, ct));

    private async Task<string> TextAsync(string key, CancellationToken ct) => (await _settings.GetOrAsync<string?>(key, null, ct))?.Trim() ?? "";
}
