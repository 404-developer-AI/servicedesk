using System.Globalization;
using System.Text.RegularExpressions;

namespace Servicedesk.Infrastructure.Marketing;

public static class MarketingBlockTypes
{
    public const string Heading = "heading";
    public const string Text = "text";
    public const string Image = "image";
    public const string ImageText = "imageText";
    public const string Button = "button";
    /// A button that asks for a ticket.
    public const string Ticket = "ticket";
    public const string Divider = "divider";
    public const string Spacer = "spacer";
    public static readonly IReadOnlySet<string> All =
        new HashSet<string> { Heading, Text, Image, ImageText, Button, Ticket, Divider, Spacer };
}

/// One block of a mail. Which fields count depends on <see cref="Type"/>:
/// heading (Text, Align), text (Html), image (ImageId, Alt, Url, Size = width
/// in %, Align), imageText (ImageId, Alt, Html, Side), button (Text, Url,
/// Align), ticket (Text = on the button, Align, QueueId, Title = ticket subject,
/// Note = on the confirmation page), spacer (Size = height in px). <see cref="MarketingDesigns.Clean"/>
/// empties the rest.
public sealed record MarketingBlock(
    string Id, string Type, string? Text = null, string? Html = null, Guid? ImageId = null, string? Alt = null,
    string? Url = null, string? Align = null, int? Size = null, string? Side = null,
    Guid? QueueId = null, string? Title = null, string? Note = null);

public sealed record MarketingDesign(string AccentColor, string BackgroundColor, IReadOnlyList<MarketingBlock> Blocks);

/// What makes a mail: the same shape for a template, a preview and a test.
public sealed record MarketingContent(string Subject, string Preheader, Guid? CategoryId, MarketingDesign Design);

/// Validation of a design from the client. Stored designs are always clean:
/// fixed block types, sanitised HTML, absolute links, plain hex colours — the
/// renderer relies on that.
public static partial class MarketingDesigns
{
    public const int MaxBlocks = 60;
    public const int MaxTextLength = 300;
    public const int MaxHtmlLength = 20_000;
    public const int MaxUrlLength = 2000;

    public static (string? Error, MarketingDesign? Design) Clean(MarketingDesign? input)
    {
        if (input?.Blocks is null) return ("The mail has no design.", null);
        if (input.Blocks.Count > MaxBlocks) return ($"A mail has at most {MaxBlocks} blocks.", null);
        if (Color(input.AccentColor) is not { } accent || Color(input.BackgroundColor) is not { } background)
            return ("Choose valid colours.", null);

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var blocks = new List<MarketingBlock>(input.Blocks.Count);
        for (var i = 0; i < input.Blocks.Count; i++)
        {
            var b = input.Blocks[i];
            var at = $"Block {i + 1}";
            if (b?.Id is null || !IdPattern().IsMatch(b.Id) || !ids.Add(b.Id)) return ($"{at} has no valid id.", null);
            if (b.Type is null || !MarketingBlockTypes.All.Contains(b.Type)) return ($"{at} has an unknown type.", null);
            if (b.Html is { Length: > MaxHtmlLength }) return ($"{at}: the text is too long.", null);
            if (Line(b.Text) is not { } text || Line(b.Alt) is not { } alt || Line(b.Title) is not { } title || Line(b.Note) is not { } note)
                return ($"{at}: use one line of at most {MaxTextLength} characters.", null);
            if (Url(b.Url) is not { } url) return ($"{at}: enter a complete link, for example https://example.com.", null);

            var align = b.Align is "center" or "right" ? b.Align : "left";
            blocks.Add(b.Type switch
            {
                MarketingBlockTypes.Heading => new(b.Id, b.Type, Text: text, Align: align),
                MarketingBlockTypes.Text => new(b.Id, b.Type, Html: MarketingHtml.Sanitize(b.Html)),
                MarketingBlockTypes.Image => new(b.Id, b.Type, ImageId: b.ImageId, Alt: alt, Url: url, Align: align,
                    Size: Math.Clamp(b.Size ?? 100, 10, 100)),
                MarketingBlockTypes.ImageText => new(b.Id, b.Type, Html: MarketingHtml.Sanitize(b.Html), ImageId: b.ImageId,
                    Alt: alt, Side: b.Side == "right" ? "right" : "left"),
                MarketingBlockTypes.Button => new(b.Id, b.Type, Text: text, Url: url, Align: align),
                MarketingBlockTypes.Ticket => new(b.Id, b.Type, Text: text, Align: align, QueueId: b.QueueId, Title: title, Note: note),
                MarketingBlockTypes.Spacer => new(b.Id, b.Type, Size: Math.Clamp(b.Size ?? 24, 8, 120)),
                _ => new(b.Id, b.Type),
            });
        }
        return (null, new MarketingDesign(accent, background, blocks));
    }

    public static IReadOnlyList<Guid> ImageIds(MarketingDesign design)
        => design.Blocks.Where(b => b.ImageId is not null).Select(b => b.ImageId!.Value).Distinct().ToList();

    /// Empty stays empty (a draft may be unfinished); null = refused.
    internal static string? Url(string? input)
    {
        var value = (input ?? "").Trim();
        if (value.Length == 0) return "";
        return value.Length <= MaxUrlLength && IsAllowedLink(value) ? value : null;
    }

    internal static bool IsAllowedLink(string value)
        => !value.Any(char.IsControl) && Uri.TryCreate(value, UriKind.Absolute, out var uri)
           && (uri.Scheme is "mailto" or "tel" || (uri.Scheme is "https" or "http" && uri.Host.Length > 0));

    /// White or near-black, whichever reads best on the colour (WCAG luminance).
    internal static string ReadableOn(string hex)
    {
        double Channel(int at)
        {
            var c = int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255d;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        var luminance = 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
        return 1.05 / (luminance + 0.05) >= (luminance + 0.05) / 0.06 ? "#ffffff" : "#1f2933";
    }

    private static string? Color(string? input)
        => input is not null && ColorPattern().IsMatch(input) ? input.ToLowerInvariant() : null;

    private static string? Line(string? input)
    {
        var value = (input ?? "").Trim();
        return value.Length <= MaxTextLength && !value.Any(char.IsControl) ? value : null;
    }

    [GeneratedRegex(@"\A[A-Za-z0-9_-]{1,40}\z")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"\A#[0-9a-fA-F]{6}\z")]
    private static partial Regex ColorPattern();
}
