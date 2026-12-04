using System.Text.RegularExpressions;

namespace Servicedesk.Infrastructure.Mail.Outbound;

/// One parsed attachment URL from an outbound body. <see cref="Raw"/> is the
/// exact text as it appears (including any <c>?inline=true</c> suffix) so the
/// rewrite can swap it verbatim.
internal sealed record BodyAttachmentReference(
    string Raw,
    Guid TicketId,
    Guid? MailMessageId,
    Guid AttachmentId);

/// The URL contract shared by the attachment download endpoints, the editor
/// and the outbound inline-image pipeline in <see cref="OutboundMailService"/>:
/// which app URLs in a mail body name an image the send path can cid-embed.
/// Pure string work — no I/O, no access decisions.
internal static partial class OutboundBodyUrls
{
    private const string GuidPattern = @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}";

    /// Matches both attachment download routes the SPA renders images from:
    ///   /api/tickets/{ticketId}/attachments/{attachmentId}
    ///   /api/tickets/{ticketId}/mail/{mailMessageId}/attachments/{attachmentId}
    /// with an optional query string (the timeline appends ?inline=true when
    /// an agent opens an image in a new tab and copies it from there).
    [GeneratedRegex(
        @"/api/tickets/(?<ticket>" + GuidPattern + ")" +
        @"(?:/mail/(?<mail>" + GuidPattern + "))?" +
        @"/attachments/(?<att>" + GuidPattern + ")" +
        @"(?:\?[^""'\s<>]*)?",
        RegexOptions.IgnoreCase)]
    internal static partial Regex BodyAttachmentUrl();

    [GeneratedRegex(@"/api/compose-templates/images/(" + GuidPattern + ")", RegexOptions.IgnoreCase)]
    private static partial Regex ComposeTemplateImageUrlRegex();

    /// An http(s) origin directly in front of one of the image routes above.
    /// The browser serialises an <c>&lt;img&gt;</c> it copies to the clipboard
    /// with an absolute src, so an image pasted as HTML (an editor without an
    /// upload handler, such as the campaign message) arrives as
    /// <c>https://desk.example.com/api/tickets/…</c>. Left in place, only the
    /// path part was rewritten to <c>cid:</c> and the wire body carried
    /// <c>https://desk.example.comcid:…</c> — a broken image for every
    /// recipient while the timeline still rendered it.
    [GeneratedRegex(
        @"https?://[^/""'\s<>]+(?=/api/(?:tickets/" + GuidPattern + "(?:/mail/" + GuidPattern + ")?/attachments/" + GuidPattern +
        "|compose-templates/images/" + GuidPattern + "))",
        RegexOptions.IgnoreCase)]
    private static partial Regex AbsoluteAppImageOrigin();

    /// Drops the origin from absolute app image URLs so the rest of the
    /// pipeline only ever sees the relative form it matches on. Safe for any
    /// origin: a URL is only ever cid-embedded after the same ownership and
    /// queue-access checks as a relative one, and a foreign install's ids
    /// never resolve here (they stay a broken link either way — both forms
    /// need a signed-in session to load).
    internal static string StripImageUrlOrigins(string bodyHtml)
        => string.IsNullOrEmpty(bodyHtml) ? bodyHtml : AbsoluteAppImageOrigin().Replace(bodyHtml, string.Empty);

    /// Distinct attachment URLs referenced anywhere in the body, in
    /// first-appearance order.
    internal static IReadOnlyList<BodyAttachmentReference> ExtractBodyAttachmentReferences(string bodyHtml)
    {
        if (string.IsNullOrEmpty(bodyHtml)) return Array.Empty<BodyAttachmentReference>();
        var refs = new List<BodyAttachmentReference>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in BodyAttachmentUrl().Matches(bodyHtml))
        {
            if (!seen.Add(m.Value)) continue;
            if (!Guid.TryParse(m.Groups["ticket"].Value, out var ticketId)) continue;
            if (!Guid.TryParse(m.Groups["att"].Value, out var attachmentId)) continue;
            Guid? mailId = null;
            if (m.Groups["mail"].Success && Guid.TryParse(m.Groups["mail"].Value, out var parsedMail))
                mailId = parsedMail;
            refs.Add(new BodyAttachmentReference(m.Value, ticketId, mailId, attachmentId));
        }
        return refs;
    }

    internal static string TicketAttachmentUrl(Guid ticketId, Guid attachmentId)
        => $"/api/tickets/{ticketId}/attachments/{attachmentId}";

    /// Distinct compose-template image ids referenced anywhere in the body,
    /// in first-appearance order.
    internal static IReadOnlyList<Guid> ExtractComposeTemplateImageIds(string bodyHtml)
    {
        if (string.IsNullOrEmpty(bodyHtml)) return Array.Empty<Guid>();
        var ids = new List<Guid>();
        foreach (Match m in ComposeTemplateImageUrlRegex().Matches(bodyHtml))
        {
            if (Guid.TryParse(m.Groups[1].Value, out var id) && !ids.Contains(id))
                ids.Add(id);
        }
        return ids;
    }

    /// The canonical URL the upload endpoint returns and the template editor
    /// embeds — the single string both sides of the rewrite agree on.
    internal static string ComposeTemplateImageUrl(Guid imageId)
        => $"/api/compose-templates/images/{imageId}";
}
