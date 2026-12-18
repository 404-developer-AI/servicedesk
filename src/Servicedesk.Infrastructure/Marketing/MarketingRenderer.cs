using System.Net;
using System.Text;

namespace Servicedesk.Infrastructure.Marketing;

/// The fixed part under every mail. <see cref="PreferencesUrl"/> null = a
/// service mail: no unsubscribe, only the reason.
public sealed record MarketingFooter(string CompanyText, string LinkText, string? PreferencesUrl, string ServiceReason);

/// Design → mail. Tables and inline styles, because Outlook uses Word to
/// show mail. The preview and the sent mail both come from here, so the
/// editor shows what is sent; the preview only adds <c>data-block</c>. What a
/// single block looks like is in <see cref="MarketingBlockRenderer"/>.
public static class MarketingRenderer
{
    private const int Width = 600;
    internal const int Padding = 32;
    internal const string Table = "role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\"";
    internal const string Font = "font-family:Arial,Helvetica,sans-serif;";

    internal static readonly MarketingMailLinks AsWritten = new("", null, new MarketingTracking(false, false));

    private const string Head = """
        <!DOCTYPE html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><meta name="color-scheme" content="light"><style>
        @media (max-width:620px){.sd-wrap{width:100%!important}.sd-pad{padding-left:20px!important;padding-right:20px!important}.sd-col{display:block!important;width:100%!important;box-sizing:border-box;padding:0 0 16px 0!important}.sd-card{display:block!important;width:100%!important;box-sizing:border-box}.sd-gap{display:block!important;width:100%!important;height:12px!important}}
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
          .Append($"<table {Table} class=\"sd-wrap\" width=\"{Width}\" bgcolor=\"#ffffff\" style=\"width:{Width}px;max-width:100%;background:#ffffff;\">");
        // A header brings its own accent line.
        if (d.Blocks.FirstOrDefault()?.Type != MarketingBlockTypes.Header)
            sb.Append($"<tr><td bgcolor=\"{d.AccentColor}\" style=\"height:6px;line-height:6px;font-size:0;\">&nbsp;</td></tr>");

        var renderer = new MarketingBlockRenderer(sb, d, recipient, imageUrl, preview, links ?? AsWritten);
        for (var i = 0; i < d.Blocks.Count; i++)
        {
            var b = d.Blocks[i];
            sb.Append(preview ? $"<tr data-block=\"{E(b.Id)}\">" : "<tr>");
            if (b.Type == MarketingBlockTypes.Header)
            {
                sb.Append("<td style=\"padding:0;\">");
            }
            else
            {
                // Blocks with the same background form one area; only its
                // edges get extra room.
                var top = Joins(d.Blocks.ElementAtOrDefault(i - 1), b) ? 0 : 24;
                var bottom = Joins(d.Blocks.ElementAtOrDefault(i + 1), b) ? 0 : 12;
                var background = MarketingColors.Of(d, b.Tone).Background;
                sb.Append($"<td class=\"sd-pad\" bgcolor=\"{background}\" style=\"background:{background};padding:{top}px {Padding}px {bottom}px {Padding}px;\">");
            }
            renderer.Append(b);
            sb.Append("</td></tr>");
        }
        sb.Append("</table>");
        Footer(sb, footer, d);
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
                MarketingBlockTypes.Header => Join("\n", text, MarketingPlaceholders.Fill(b.Note ?? "", recipient)),
                MarketingBlockTypes.Callout => Join("\n", text, MarketingHtml.ToText(b.Html ?? "", recipient, links.Url)),
                MarketingBlockTypes.Facts or MarketingBlockTypes.Steps or MarketingBlockTypes.Columns => string.Join("\n",
                    (b.Items ?? []).Select((item, i) => (b.Type == MarketingBlockTypes.Steps ? $"{i + 1}. " : "- ")
                        + Join(": ", MarketingPlaceholders.Fill(item.Title ?? "", recipient), MarketingPlaceholders.Fill(item.Text ?? "", recipient)))),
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

    private static bool Joins(MarketingBlock? neighbour, MarketingBlock b)
        => neighbour is not null && neighbour.Type != MarketingBlockTypes.Header && neighbour.Tone == b.Tone;

    private static string Join(string separator, params string[] parts) => string.Join(separator, parts.Where(p => p.Length > 0));

    private static void Footer(StringBuilder sb, MarketingFooter footer, MarketingDesign d)
    {
        // The background is free to choose, so the small print follows it.
        var color = MarketingColors.Contrast("#52606d", d.BackgroundColor) >= 4.5 ? "#52606d" : MarketingColors.ReadableOn(d.BackgroundColor);
        sb.Append($"<table {Table} class=\"sd-wrap\" width=\"{Width}\" style=\"width:{Width}px;max-width:100%;\">")
          .Append($"<tr><td align=\"center\" style=\"padding:20px 24px;{Font}font-size:12px;line-height:18px;color:{color};\">");
        if (footer.CompanyText.Length > 0) sb.Append(E(footer.CompanyText).ReplaceLineEndings("<br>")).Append("<br><br>");
        sb.Append(footer.PreferencesUrl is { } url
            ? $"<a href=\"{E(url)}\" target=\"_blank\" style=\"color:{color};text-decoration:underline;\">{E(footer.LinkText)}</a>"
            : E(footer.ServiceReason));
        sb.Append("</td></tr></table>");
    }

    internal static string Fill(string? text, MarketingRecipient recipient) => E(MarketingPlaceholders.Fill(text ?? "", recipient));

    internal static string E(string value) => WebUtility.HtmlEncode(value);
}
