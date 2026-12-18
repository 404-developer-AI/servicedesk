using System.Text;
using static Servicedesk.Infrastructure.Marketing.MarketingRenderer;

namespace Servicedesk.Infrastructure.Marketing;

/// The HTML of the blocks of one mail. Colours and padding sit on table cells
/// (bgcolor too): Outlook ignores both on links and divs.
internal sealed class MarketingBlockRenderer(StringBuilder sb, MarketingDesign design, MarketingRecipient recipient,
    Func<Guid, string?> imageUrl, bool preview, MarketingMailLinks links)
{
    private const int Inner = 600 - 2 * Padding;
    private const int SideImageWidth = 200;
    private const int Gap = 12;

    public void Append(MarketingBlock b)
    {
        var p = MarketingColors.Of(design, b.Tone);
        switch (b.Type)
        {
            case MarketingBlockTypes.Header: Header(b); break;
            case MarketingBlockTypes.Heading: Heading(b, p); break;
            case MarketingBlockTypes.Text:
                sb.Append($"<div style=\"{Body(p)}text-align:{b.Align ?? "left"};\">").Append(Rich(b, p)).Append("</div>");
                break;
            case MarketingBlockTypes.Callout: Callout(b, p); break;
            case MarketingBlockTypes.Facts or MarketingBlockTypes.Columns: Cards(b, p); break;
            case MarketingBlockTypes.Steps: Steps(b, p); break;
            case MarketingBlockTypes.Image:
                var image = Image(b, Inner * (b.Size ?? 100) / 100);
                if (b.Url is { Length: > 0 }) image = $"<a href=\"{E(links.Url(b.Url))}\" target=\"_blank\">{image}</a>";
                sb.Append($"<div style=\"padding:0 0 16px 0;text-align:{b.Align};\">").Append(image).Append("</div>");
                break;
            case MarketingBlockTypes.ImageText:
                var pad = b.Side == "right" ? "0 0 16px 20px" : "0 20px 16px 0";
                var picture = $"<td class=\"sd-col\" width=\"{SideImageWidth}\" valign=\"top\" style=\"width:{SideImageWidth}px;padding:{pad};\">{Image(b, SideImageWidth)}</td>";
                var words = $"<td class=\"sd-col\" valign=\"top\" style=\"{Body(p)}padding:0 0 4px 0;\">{Rich(b, p)}</td>";
                sb.Append($"<table {Table} width=\"100%\"><tr>").Append(b.Side == "right" ? words + picture : picture + words).Append("</tr></table>");
                break;
            case MarketingBlockTypes.Button or MarketingBlockTypes.Ticket: Button(b, p); break;
            case MarketingBlockTypes.Divider:
                var (line, color) = b.Variant == "accent" ? (3, b.Tone == MarketingTones.Accent ? p.Text : design.AccentColor) : (1, p.Line);
                sb.Append($"<div style=\"border-top:{line}px solid {color};height:20px;line-height:20px;font-size:0;margin-top:8px;\">&nbsp;</div>");
                break;
            case MarketingBlockTypes.Spacer:
                sb.Append($"<div style=\"height:{b.Size}px;line-height:{b.Size}px;font-size:0;\">&nbsp;</div>");
                break;
        }
    }

    private void Header(MarketingBlock b)
    {
        var p = MarketingColors.Of(design, b.Tone ?? MarketingTones.Dark);
        var logo = b.ImageId is null ? "" : Image(b, b.Size ?? MarketingDesigns.DefaultLogoWidth);
        var title = string.IsNullOrEmpty(b.Text) ? "" : $"<h1 style=\"margin:0;{Font}font-size:28px;line-height:36px;font-weight:bold;color:{p.Text};\">{Fill(b.Text, recipient)}</h1>";
        var note = string.IsNullOrEmpty(b.Note) ? "" : $"<div style=\"padding:8px 0 0 0;{Font}font-size:16px;line-height:24px;color:{p.Text};\">{Fill(b.Note, recipient)}</div>";
        var inside = b.Variant == "inside" && logo.Length > 0;

        sb.Append($"<table {Table} width=\"100%\">");
        if (logo.Length > 0 && !inside)
            sb.Append($"<tr><td class=\"sd-pad\" align=\"{b.Align}\" bgcolor=\"#ffffff\" style=\"background:#ffffff;padding:20px {Padding}px;\">{logo}</td></tr>");
        if (title.Length + note.Length > 0 || inside)
        {
            sb.Append($"<tr><td class=\"sd-pad\" align=\"{b.Align}\" bgcolor=\"{p.Background}\" style=\"background:{p.Background};padding:28px {Padding}px;text-align:{b.Align};\">");
            if (inside) sb.Append($"<div style=\"padding:0 0 {(title.Length + note.Length > 0 ? 20 : 0)}px 0;\">{logo}</div>");
            sb.Append(title).Append(note).Append("</td></tr>");
        }
        var line = b.Tone == MarketingTones.Accent ? design.DarkColor ?? MarketingColors.DefaultDark : design.AccentColor;
        sb.Append($"<tr><td bgcolor=\"{line}\" style=\"height:4px;line-height:4px;font-size:0;\">&nbsp;</td></tr></table>");
    }

    private void Heading(MarketingBlock b, MarketingPalette p)
    {
        var accent = b.Variant == "accent";
        sb.Append($"<h2 style=\"margin:0 0 {(accent ? 8 : 12)}px 0;{Font}font-size:22px;line-height:30px;font-weight:bold;color:{p.Text};text-align:{b.Align};\">")
          .Append(Fill(b.Text, recipient)).Append("</h2>");
        if (accent)
            sb.Append($"<table {Table} width=\"100%\"><tr><td align=\"{b.Align}\" style=\"padding:0 0 16px 0;\"><table {Table}><tr><td width=\"48\" bgcolor=\"{(b.Tone == MarketingTones.Accent ? p.Text : design.AccentColor)}\" style=\"width:48px;height:4px;line-height:4px;font-size:0;\">&nbsp;</td></tr></table></td></tr></table>");
    }

    private void Callout(MarketingBlock b, MarketingPalette p)
    {
        // On its own soft background the link colour may differ, the text not.
        sb.Append($"<table {Table} width=\"100%\"><tr><td width=\"5\" bgcolor=\"{p.Button}\" style=\"width:5px;font-size:0;\">&nbsp;</td>")
          .Append($"<td bgcolor=\"{p.Soft}\" style=\"background:{p.Soft};padding:16px 20px 6px 20px;{Body(p)}\">");
        if (!string.IsNullOrEmpty(b.Text)) sb.Append($"<div style=\"font-weight:bold;font-size:17px;padding:0 0 6px 0;\">{Fill(b.Text, recipient)}</div>");
        sb.Append(Rich(b, p)).Append("</td></tr></table>").Append(Space(20));
    }

    /// Facts (a large value with a label) and columns (icon, title, text):
    /// cells next to each other that stack on a phone.
    private void Cards(MarketingBlock b, MarketingPalette p)
    {
        var items = b.Items ?? [];
        if (items.Count == 0) { Empty(); return; }
        var facts = b.Type == MarketingBlockTypes.Facts;
        var width = (Inner - Gap * (items.Count - 1)) / items.Count;
        sb.Append($"<table {Table} width=\"100%\"><tr>");
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (i > 0) sb.Append($"<td class=\"sd-gap\" width=\"{Gap}\" style=\"width:{Gap}px;font-size:0;line-height:0;\">&nbsp;</td>");
            sb.Append($"<td class=\"sd-card\" width=\"{width}\" valign=\"top\" {(facts ? "align=\"center\" " : "")}bgcolor=\"{p.Soft}\" ")
              .Append($"style=\"width:{width}px;background:{p.Soft};border-top:3px solid {p.Button};padding:16px;{Font}color:{p.Text};\">");
            if (Icon(item, p) is { } icon) sb.Append($"<div style=\"padding:0 0 10px 0;\">{icon}</div>");
            if (item.Title is { Length: > 0 })
                sb.Append($"<div style=\"font-weight:bold;{(facts ? $"font-size:20px;line-height:26px;color:{p.Link};" : "font-size:16px;line-height:22px;padding:0 0 4px 0;")}\">{Fill(item.Title, recipient)}</div>");
            if (item.Text is { Length: > 0 }) sb.Append($"<div style=\"font-size:14px;line-height:20px;\">{Fill(item.Text, recipient)}</div>");
            sb.Append("</td>");
        }
        sb.Append("</tr></table>").Append(Space(20));
    }

    private void Steps(MarketingBlock b, MarketingPalette p)
    {
        var items = b.Items ?? [];
        if (items.Count == 0) { Empty(); return; }
        sb.Append($"<table {Table} width=\"100%\">");
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            sb.Append($"<tr><td width=\"56\" valign=\"top\" style=\"width:56px;padding:0 0 16px 0;\">{Icon(item, p) ?? Badge((i + 1).ToString(), p)}</td>")
              .Append($"<td valign=\"top\" style=\"{Body(p)}padding:0 0 16px 0;\">");
            if (item.Title is { Length: > 0 }) sb.Append($"<div style=\"font-weight:bold;\">{Fill(item.Title, recipient)}</div>");
            if (item.Text is { Length: > 0 }) sb.Append($"<div style=\"font-size:15px;line-height:22px;\">{Fill(item.Text, recipient)}</div>");
            sb.Append("</td></tr>");
        }
        sb.Append("</table>").Append(Space(4));
    }

    private void Button(MarketingBlock b, MarketingPalette p)
    {
        var href = b.Type == MarketingBlockTypes.Ticket ? links.Ticket(b.Id) : links.Url(b.Url ?? "");
        sb.Append($"<table {Table} align=\"{b.Align}\"><tr><td bgcolor=\"{p.Button}\" style=\"border-radius:6px;padding:12px 24px;\">")
          .Append($"<a href=\"{E(href)}\" target=\"_blank\" style=\"{Font}font-size:16px;line-height:20px;font-weight:bold;color:{MarketingColors.ReadableOn(p.Button)};text-decoration:none;display:inline-block;\">")
          .Append(Fill(b.Text, recipient))
          .Append("</a></td></tr></table><div style=\"clear:both;height:20px;line-height:20px;font-size:0;\">&nbsp;</div>");
    }

    private string? Icon(MarketingItem item, MarketingPalette p)
        => item.Icon is { } name && imageUrl(MarketingIcons.Id(name, p.Button)) is { } src
            ? Badge($"<img src=\"{E(src)}\" width=\"20\" height=\"20\" alt=\"\" border=\"0\" style=\"width:20px;height:20px;border:0;vertical-align:middle;\">", p)
            : null;

    private static string Badge(string content, MarketingPalette p)
        => $"<table {Table}><tr><td width=\"40\" height=\"40\" align=\"center\" valign=\"middle\" bgcolor=\"{p.Button}\" "
           + $"style=\"width:40px;height:40px;border-radius:20px;{Font}font-size:17px;line-height:20px;font-weight:bold;color:{MarketingColors.ReadableOn(p.Button)};\">{content}</td></tr></table>";

    private string Image(MarketingBlock b, int width)
    {
        if (b.ImageId is { } id && imageUrl(id) is { } src)
            return $"<img src=\"{E(src)}\" width=\"{width}\" alt=\"{E(b.Alt ?? "")}\" border=\"0\" style=\"width:{width}px;max-width:100%;height:auto;border:0;\">";
        return preview ? Placeholder("No image chosen yet") : "";
    }

    private void Empty()
    {
        if (preview) sb.Append(Placeholder("Nothing added yet")).Append(Space(16));
    }

    private static string Placeholder(string text)
        => $"<div style=\"{Font}font-size:13px;color:#52606d;background:#eef1f4;padding:32px 8px;text-align:center;\">{text}</div>";

    private static string Space(int px) => $"<div style=\"height:{px}px;line-height:{px}px;font-size:0;\">&nbsp;</div>";

    private static string Body(MarketingPalette p) => $"{Font}font-size:16px;line-height:24px;color:{p.Text};";

    private string Rich(MarketingBlock b, MarketingPalette p) => MarketingHtml.Render(b.Html ?? "", recipient, p.Link, links.Url);
}
