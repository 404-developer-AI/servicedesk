using System.Net;
using System.Text;

namespace Servicedesk.Infrastructure.Marketing;

/// The fixed part under every mail. <see cref="PreferencesUrl"/> null = a
/// service mail: no unsubscribe, only the reason.
public sealed record MarketingFooter(string CompanyText, string LinkText, string? PreferencesUrl, string ServiceReason);

/// Design → mail. Tables and inline styles, because Outlook uses Word to
/// show mail. The preview and the sent mail both come from here, so the
/// editor shows what is sent; the preview only adds <c>data-block</c>.
public static class MarketingRenderer
{
    private const int Width = 600;
    private const int Padding = 32;
    private const int Inner = Width - 2 * Padding;
    private const int SideImageWidth = 200;
    private const string Table = "role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\"";
    private const string Font = "font-family:Arial,Helvetica,sans-serif;";
    private const string TextStyle = Font + "font-size:16px;line-height:24px;color:#1f2933;";

    private static readonly MarketingMailLinks AsWritten = new("", null, new MarketingTracking(false, false));

    private const string Head = """
        <!DOCTYPE html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><meta name="color-scheme" content="light"><style>
        @media (max-width:620px){.sd-wrap{width:100%!important}.sd-pad{padding-left:20px!important;padding-right:20px!important}.sd-col{display:block!important;width:100%!important;box-sizing:border-box;padding:0 0 16px 0!important}}
        </style>
        """;

    public static string Html(MarketingContent content, MarketingRecipient recipient, MarketingFooter footer,
        Func<Guid, string?> imageUrl, bool preview = false, MarketingMailLinks? links = null)
    {
        var d = content.Design;
        var sb = new StringBuilder(Head);
        sb.Append("<title>").Append(Fill(content.Subject, recipient)).Append("</title></head>")
          .Append($"<body style=\"margin:0;padding:0;background:{d.BackgroundColor};\">");
        // The line mail programs show next to the subject.
        if (content.Preheader.Length > 0)
            sb.Append("<div style=\"display:none;max-height:0;overflow:hidden;mso-hide:all;\">").Append(Fill(content.Preheader, recipient)).Append("</div>");
        sb.Append($"<table {Table} width=\"100%\" bgcolor=\"{d.BackgroundColor}\"><tr><td align=\"center\" style=\"padding:24px 12px;\">")
          .Append($"<table {Table} class=\"sd-wrap\" width=\"{Width}\" bgcolor=\"#ffffff\" style=\"width:{Width}px;max-width:100%;background:#ffffff;\">")
          .Append($"<tr><td bgcolor=\"{d.AccentColor}\" style=\"height:6px;line-height:6px;font-size:0;\">&nbsp;</td></tr>")
          .Append("<tr><td style=\"height:24px;line-height:24px;font-size:0;\">&nbsp;</td></tr>");
        foreach (var b in d.Blocks)
        {
            sb.Append(preview ? $"<tr data-block=\"{E(b.Id)}\">" : "<tr>")
              .Append($"<td class=\"sd-pad\" style=\"padding:0 {Padding}px;\">");
            Block(sb, b, d, recipient, imageUrl, preview, links ?? AsWritten);
            sb.Append("</td></tr>");
        }
        sb.Append("<tr><td style=\"height:20px;line-height:20px;font-size:0;\">&nbsp;</td></tr></table>");
        Footer(sb, footer);
        if (links?.OpenPixel is { } pixel) sb.Append($"<img src=\"{E(pixel)}\" width=\"1\" height=\"1\" alt=\"\" border=\"0\" style=\"width:1px;height:1px;border:0;\">");
        return sb.Append("</td></tr></table></body></html>").ToString();
    }

    public static string Text(MarketingContent content, MarketingRecipient recipient, MarketingFooter footer, MarketingMailLinks? links = null)
    {
        links ??= AsWritten;
        var parts = new List<string>();
        foreach (var b in content.Design.Blocks)
        {
            var text = MarketingPlaceholders.Fill(b.Text ?? "", recipient);
            parts.Add(b.Type switch
            {
                MarketingBlockTypes.Heading => text,
                MarketingBlockTypes.Text or MarketingBlockTypes.ImageText => MarketingHtml.ToText(b.Html ?? "", recipient, links.Url),
                MarketingBlockTypes.Button => $"{text}: {links.Url(b.Url ?? "")}",
                MarketingBlockTypes.Ticket => $"{text}: {links.Ticket(b.Id)}",
                MarketingBlockTypes.Image when b.Alt is { Length: > 0 } => $"[{b.Alt}] {links.Url(b.Url ?? "")}".TrimEnd(),
                MarketingBlockTypes.Divider => "----------",
                _ => "",
            });
        }
        parts.Add("--");
        parts.Add(footer.CompanyText);
        parts.Add(footer.PreferencesUrl is { } url ? $"{footer.LinkText}: {url}" : footer.ServiceReason);
        return string.Join("\n\n", parts.Where(p => p.Length > 0)).ReplaceLineEndings("\r\n");
    }

    private static void Block(StringBuilder sb, MarketingBlock b, MarketingDesign d, MarketingRecipient recipient,
        Func<Guid, string?> imageUrl, bool preview, MarketingMailLinks links)
    {
        switch (b.Type)
        {
            case MarketingBlockTypes.Heading:
                sb.Append($"<h2 style=\"margin:0 0 12px 0;{Font}font-size:24px;line-height:32px;font-weight:bold;color:#1f2933;text-align:{b.Align};\">")
                  .Append(Fill(b.Text, recipient)).Append("</h2>");
                break;
            case MarketingBlockTypes.Text:
                sb.Append($"<div style=\"{TextStyle}\">").Append(MarketingHtml.Render(b.Html ?? "", recipient, d.AccentColor, links.Url)).Append("</div>");
                break;
            case MarketingBlockTypes.Image:
                var image = Image(b, Inner * (b.Size ?? 100) / 100, imageUrl, preview);
                if (b.Url is { Length: > 0 }) image = $"<a href=\"{E(links.Url(b.Url))}\" target=\"_blank\">{image}</a>";
                sb.Append($"<div style=\"padding:0 0 16px 0;text-align:{b.Align};\">").Append(image).Append("</div>");
                break;
            case MarketingBlockTypes.ImageText:
                var pad = b.Side == "right" ? "0 0 16px 20px" : "0 20px 16px 0";
                var picture = $"<td class=\"sd-col\" width=\"{SideImageWidth}\" valign=\"top\" style=\"width:{SideImageWidth}px;padding:{pad};\">{Image(b, SideImageWidth, imageUrl, preview)}</td>";
                var words = $"<td class=\"sd-col\" valign=\"top\" style=\"{TextStyle}padding:0 0 4px 0;\">{MarketingHtml.Render(b.Html ?? "", recipient, d.AccentColor, links.Url)}</td>";
                sb.Append($"<table {Table} width=\"100%\"><tr>").Append(b.Side == "right" ? words + picture : picture + words).Append("</tr></table>");
                break;
            case MarketingBlockTypes.Button or MarketingBlockTypes.Ticket:
                // The colour and padding are on the cell: Outlook ignores both
                // on a link.
                sb.Append($"<table {Table} align=\"{b.Align}\"><tr><td bgcolor=\"{d.AccentColor}\" style=\"border-radius:6px;padding:12px 24px;\">")
                  .Append($"<a href=\"{E(b.Type == MarketingBlockTypes.Ticket ? links.Ticket(b.Id) : links.Url(b.Url ?? ""))}\" target=\"_blank\" style=\"{Font}font-size:16px;line-height:20px;font-weight:bold;color:{MarketingDesigns.ReadableOn(d.AccentColor)};text-decoration:none;display:inline-block;\">")
                  .Append(Fill(b.Text, recipient))
                  .Append("</a></td></tr></table><div style=\"clear:both;height:20px;line-height:20px;font-size:0;\">&nbsp;</div>");
                break;
            case MarketingBlockTypes.Divider:
                sb.Append("<div style=\"border-top:1px solid #d9dee3;height:20px;line-height:20px;font-size:0;margin-top:8px;\">&nbsp;</div>");
                break;
            case MarketingBlockTypes.Spacer:
                sb.Append($"<div style=\"height:{b.Size}px;line-height:{b.Size}px;font-size:0;\">&nbsp;</div>");
                break;
        }
    }

    private static string Image(MarketingBlock b, int width, Func<Guid, string?> imageUrl, bool preview)
    {
        if (b.ImageId is { } id && imageUrl(id) is { } src)
            return $"<img src=\"{E(src)}\" width=\"{width}\" alt=\"{E(b.Alt ?? "")}\" border=\"0\" style=\"width:{width}px;max-width:100%;height:auto;border:0;\">";
        return preview
            ? $"<div style=\"{Font}font-size:13px;color:#616e7c;background:#eef1f4;padding:32px 8px;text-align:center;\">No image chosen yet</div>"
            : "";
    }

    private static void Footer(StringBuilder sb, MarketingFooter footer)
    {
        sb.Append($"<table {Table} class=\"sd-wrap\" width=\"{Width}\" style=\"width:{Width}px;max-width:100%;\">")
          .Append($"<tr><td align=\"center\" style=\"padding:20px 24px;{Font}font-size:12px;line-height:18px;color:#52606d;\">");
        if (footer.CompanyText.Length > 0) sb.Append(E(footer.CompanyText).ReplaceLineEndings("<br>")).Append("<br><br>");
        sb.Append(footer.PreferencesUrl is { } url
            ? $"<a href=\"{E(url)}\" target=\"_blank\" style=\"color:#52606d;text-decoration:underline;\">{E(footer.LinkText)}</a>"
            : E(footer.ServiceReason));
        sb.Append("</td></tr></table>");
    }

    private static string Fill(string? text, MarketingRecipient recipient) => E(MarketingPlaceholders.Fill(text ?? "", recipient));

    private static string E(string value) => WebUtility.HtmlEncode(value);
}
