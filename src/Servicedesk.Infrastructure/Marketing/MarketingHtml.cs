using System.Text;
using AngleSharp.Dom;
using Ganss.Xss;

namespace Servicedesk.Infrastructure.Marketing;

/// The rich text of a mail: paragraphs, lists, bold/italic/underline and
/// links with an absolute address. Nothing else is stored, sent or shown.
public static class MarketingHtml
{
    private static readonly HtmlSanitizer Sanitizer = Build();

    public static string Sanitize(string? html)
        => string.IsNullOrWhiteSpace(html) ? string.Empty : Sanitizer.Sanitize(html).Trim();

    /// Mail-ready HTML: inline styles (mail programs drop stylesheets) and the
    /// placeholders filled. Values go into text nodes, so they can't add HTML.
    public static string Render(string html, MarketingRecipient recipient, string linkColor, Func<string, string>? link = null)
    {
        var body = Parse(html);
        foreach (var text in body.Descendants<IText>().ToList()) text.Data = MarketingPlaceholders.Fill(text.Data, recipient);
        foreach (var el in body.QuerySelectorAll("*"))
        {
            var style = el.LocalName switch
            {
                // Tiptap wraps every list item in a paragraph; its margin
                // would spread the list out.
                "p" when el.ParentElement?.LocalName == "li" => "margin:0;",
                "p" => "margin:0 0 12px 0;",
                "ul" or "ol" => "margin:0 0 12px 0;padding-left:24px;",
                "li" => "margin:0 0 4px 0;",
                "a" => $"color:{linkColor};text-decoration:underline;",
                _ => null,
            };
            if (style is not null) el.SetAttribute("style", style);
            if (link is not null && el.LocalName == "a" && el.GetAttribute("href") is { } href && !ShowsAddress(el)) el.SetAttribute("href", link(href));
        }
        return body.InnerHtml;
    }

    /// The same content for the plain-text part.
    public static string ToText(string html, MarketingRecipient recipient, Func<string, string>? link = null)
    {
        var sb = new StringBuilder();
        Write(Parse(html), sb, recipient, link);
        return string.Join("\n", sb.ToString().Split('\n').Select(l => l.TrimEnd())).Trim();
    }

    public static string PlainText(string? html) => string.IsNullOrWhiteSpace(html) ? "" : Parse(html).TextContent.Trim();

    public static IReadOnlyList<(string Url, string Text)> Links(string? html)
        => string.IsNullOrWhiteSpace(html) ? []
            : Parse(html).QuerySelectorAll("a[href]").Select(a => (a.GetAttribute("href")!, a.TextContent.Trim())).ToList();

    /// A link whose text is a web address keeps leading straight there: mail
    /// filters take a text that names another address for phishing.
    private static bool ShowsAddress(IElement a)
    {
        var text = a.TextContent.Trim();
        return text.Contains("://", StringComparison.Ordinal) || text.StartsWith("www.", StringComparison.OrdinalIgnoreCase);
    }

    /// Keeps the text of a link but drops the link itself unless its address
    /// is in <paramref name="allowed"/> (AI text must not bring its own links).
    public static string KeepLinks(string html, IReadOnlySet<string> allowed)
    {
        var body = Parse(html);
        foreach (var a in body.QuerySelectorAll("a"))
            if (!allowed.Contains(a.GetAttribute("href") ?? "")) a.Replace(a.ChildNodes.ToArray());
        return body.InnerHtml.Trim();
    }

    private static IElement Parse(string html) => Sanitizer.SanitizeDom(html).Body!;

    private static void Write(INode node, StringBuilder sb, MarketingRecipient recipient, Func<string, string>? link)
    {
        var number = 0;
        foreach (var child in node.ChildNodes)
        {
            switch (child)
            {
                case IText text:
                    sb.Append(MarketingPlaceholders.Fill(text.Data, recipient));
                    break;
                case IElement { LocalName: "br" }:
                    sb.Append('\n');
                    break;
                case IElement { LocalName: "a" } a:
                    Write(a, sb, recipient, link);
                    var href = a.GetAttribute("href") ?? "";
                    if (href.Length > 0 && a.TextContent.Trim() != href) sb.Append(" (").Append(link is null || ShowsAddress(a) ? href : link(href)).Append(')');
                    break;
                case IElement { LocalName: "li" } li:
                    sb.Append(li.ParentElement?.LocalName == "ol" ? $"{++number}. " : "- ");
                    var item = new StringBuilder();
                    Write(li, item, recipient, link);
                    sb.Append(item.ToString().Trim()).Append('\n');
                    break;
                case IElement { LocalName: "p" or "ul" or "ol" } block:
                    Write(block, sb, recipient, link);
                    sb.Append(block.LocalName == "p" ? "\n\n" : "\n");
                    break;
                default:
                    Write(child, sb, recipient, link);
                    break;
            }
        }
    }

    private static HtmlSanitizer Build()
    {
        var s = new HtmlSanitizer();
        s.AllowedTags.Clear();
        foreach (var tag in new[] { "p", "br", "strong", "b", "em", "i", "u", "ul", "ol", "li", "a" }) s.AllowedTags.Add(tag);
        s.AllowedAttributes.Clear();
        s.AllowedAttributes.Add("href");
        s.AllowedSchemes.Clear();
        foreach (var scheme in new[] { "http", "https", "mailto", "tel" }) s.AllowedSchemes.Add(scheme);
        s.AllowedCssProperties.Clear();
        s.AllowedAtRules.Clear();
        s.AllowDataAttributes = false;
        s.KeepChildNodes = true;
        // A relative link means nothing in a mail.
        s.PostProcessNode += (_, e) =>
        {
            if (e.Node is IElement { LocalName: "a" } a && a.GetAttribute("href") is { } href && !MarketingDesigns.IsAllowedLink(href))
                a.RemoveAttribute("href");
        };
        return s;
    }
}
