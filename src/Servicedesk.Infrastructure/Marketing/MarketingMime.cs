using System.Text;

namespace Servicedesk.Infrastructure.Marketing;

/// <see cref="OneClickUnsubscribeUrl"/> null = a service mail, which has no
/// unsubscribe headers. The HTML shows <see cref="Images"/> with cid: links.
public sealed record MarketingMail(
    string From, string FromName, string To, string Subject, string Html, string Text, string? OneClickUnsubscribeUrl,
    IReadOnlyList<MarketingMailImage>? Images = null);

public sealed record MarketingMailImage(string ContentId, string MimeType, byte[] Data);

/// Builds the raw mail. Graph's JSON message only accepts custom headers that
/// start with "x-", so the unsubscribe headers mail programs act on
/// (List-Unsubscribe, RFC 2369, and List-Unsubscribe-Post, RFC 8058) can only
/// travel in a MIME message. Every value that ends up in a header is refused
/// when it holds a line break, so input can never add a header.
public static class MarketingMime
{
    public static byte[] Build(MarketingMail mail)
    {
        if (MarketingEmail.Normalize(mail.From) is not { } from) throw new ArgumentException("Invalid sender address.", nameof(mail));
        if (MarketingEmail.Normalize(mail.To) is not { } to) throw new ArgumentException("Invalid recipient address.", nameof(mail));
        Uri? url = null;
        if (mail.OneClickUnsubscribeUrl is not null
            && (!Uri.TryCreate(mail.OneClickUnsubscribeUrl, UriKind.Absolute, out url) || url.Scheme != Uri.UriSchemeHttps))
            throw new ArgumentException("The one-click unsubscribe link must be https.", nameof(mail));

        var boundary = "=_sd_" + Guid.NewGuid().ToString("N");
        var sb = new StringBuilder();
        Header(sb, "From", mail.FromName.Trim().Length == 0 ? from : $"{Encode(mail.FromName.Trim())} <{from}>");
        Header(sb, "To", to);
        Header(sb, "Subject", Encode(mail.Subject));
        if (url is not null)
        {
            Header(sb, "List-Unsubscribe", $"<{url.AbsoluteUri}>");
            Header(sb, "List-Unsubscribe-Post", "List-Unsubscribe=One-Click");
        }
        Header(sb, "MIME-Version", "1.0");
        // Images wrap around the two versions of the text.
        var images = mail.Images ?? [];
        var outer = "=_sd_" + Guid.NewGuid().ToString("N");
        if (images.Count > 0)
        {
            Header(sb, "Content-Type", $"multipart/related; type=\"multipart/alternative\"; boundary=\"{outer}\"");
            sb.Append("\r\n--").Append(outer).Append("\r\n");
        }
        Header(sb, "Content-Type", $"multipart/alternative; boundary=\"{boundary}\"");
        sb.Append("\r\n");
        Part(sb, boundary, "text/plain", mail.Text);
        Part(sb, boundary, "text/html", mail.Html);
        sb.Append("--").Append(boundary).Append("--\r\n");
        foreach (var image in images)
        {
            sb.Append("--").Append(outer).Append("\r\n");
            Header(sb, "Content-Type", image.MimeType);
            Header(sb, "Content-ID", $"<{image.ContentId}>");
            Header(sb, "Content-Disposition", "inline");
            Header(sb, "Content-Transfer-Encoding", "base64");
            sb.Append("\r\n").Append(Convert.ToBase64String(image.Data, Base64FormattingOptions.InsertLineBreaks)).Append("\r\n");
        }
        if (images.Count > 0) sb.Append("--").Append(outer).Append("--\r\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    private static void Header(StringBuilder sb, string name, string value)
    {
        foreach (var c in value)
            if (c is '\r' or '\n' && !IsFold(value)) throw new ArgumentException($"Line break in the {name} header.");
        sb.Append(name).Append(": ").Append(value).Append("\r\n");
    }

    /// Only the folds <see cref="Encode"/> writes itself (CRLF + space).
    private static bool IsFold(string value)
    {
        var rest = value.Replace("\r\n ", string.Empty);
        return !rest.Contains('\r') && !rest.Contains('\n') && value.StartsWith("=?utf-8?B?", StringComparison.Ordinal);
    }

    /// RFC 2047 encoded words, always: every character is safe that way. A
    /// word holds at most 75 characters and never splits a character.
    private static string Encode(string value)
    {
        if (value.Contains('\r') || value.Contains('\n')) throw new ArgumentException("Line break in a header value.");
        var words = new List<string>();
        var chunk = new StringBuilder();
        var bytes = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            if (bytes + rune.Utf8SequenceLength > 42) Flush();
            chunk.Append(rune.ToString());
            bytes += rune.Utf8SequenceLength;
        }
        Flush();
        return string.Join("\r\n ", words);

        void Flush()
        {
            if (chunk.Length == 0) return;
            words.Add("=?utf-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(chunk.ToString())) + "?=");
            chunk.Clear();
            bytes = 0;
        }
    }

    private static void Part(StringBuilder sb, string boundary, string type, string content)
    {
        sb.Append("--").Append(boundary).Append("\r\n")
          .Append("Content-Type: ").Append(type).Append("; charset=utf-8\r\n")
          .Append("Content-Transfer-Encoding: base64\r\n\r\n")
          .Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(content), Base64FormattingOptions.InsertLineBreaks))
          .Append("\r\n");
    }
}
