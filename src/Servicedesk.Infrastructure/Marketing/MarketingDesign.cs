using System.Text.RegularExpressions;

namespace Servicedesk.Infrastructure.Marketing;

public static class MarketingBlockTypes
{
    /// Logo and title on a coloured band, edge to edge.
    public const string Header = "header";
    public const string Heading = "heading";
    public const string Text = "text";
    /// A framed message that has to stand out.
    public const string Callout = "callout";
    /// Two to four short values next to each other: dates, numbers.
    public const string Facts = "facts";
    /// Numbered or with icons, below each other.
    public const string Steps = "steps";
    /// Two or three short texts next to each other.
    public const string Columns = "columns";
    public const string Image = "image";
    public const string ImageText = "imageText";
    public const string Button = "button";
    /// A button that asks for a ticket.
    public const string Ticket = "ticket";
    public const string Divider = "divider";
    public const string Spacer = "spacer";
    public static readonly IReadOnlySet<string> All =
        new HashSet<string> { Header, Heading, Text, Callout, Facts, Steps, Columns, Image, ImageText, Button, Ticket, Divider, Spacer };

    /// How many items a block holds at most; 0 = it has none.
    public static int MaxItems(string type) => type switch { Facts => 4, Columns => 3, Steps => 8, _ => 0 };
}

/// One part of a facts, steps or columns block; plain text only.
public sealed record MarketingItem(string? Icon = null, string? Title = null, string? Text = null);

/// One block of a mail. Which fields count depends on <see cref="Type"/>:
/// header (Text = title, Note = line below it, ImageId = logo, Alt, Size = logo
/// width in px, Variant inside = logo on the colour instead of on white,
/// Align), heading (Text, Align, Variant accent = with a line), text (Html, Align),
/// callout (Text = title, Html), facts / steps / columns (Items), image
/// (ImageId, Alt, Url, Size = width in %, Align), imageText (ImageId, Alt,
/// Html, Side), button (Text, Url, Align), ticket (Text = on the button, Align,
/// QueueId, Title = ticket subject, Note = on the confirmation page), divider
/// (Variant accent), spacer (Size = height in px). Tone is the background of
/// any block. <see cref="MarketingDesigns.Clean"/> empties the rest.
public sealed record MarketingBlock(
    string Id, string Type, string? Text = null, string? Html = null, Guid? ImageId = null, string? Alt = null,
    string? Url = null, string? Align = null, int? Size = null, string? Side = null,
    Guid? QueueId = null, string? Title = null, string? Note = null,
    string? Tone = null, string? Variant = null, IReadOnlyList<MarketingItem>? Items = null);

/// DarkColor and TextColor are null in designs from before they existed.
public sealed record MarketingDesign(string AccentColor, string BackgroundColor, IReadOnlyList<MarketingBlock> Blocks,
    string? DarkColor = null, string? TextColor = null);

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
    public const int DefaultLogoWidth = 180;

    public static (string? Error, MarketingDesign? Design) Clean(MarketingDesign? input)
    {
        if (input?.Blocks is null) return ("The mail has no design.", null);
        if (input.Blocks.Count > MaxBlocks) return ($"A mail has at most {MaxBlocks} blocks.", null);
        if (Color(input.AccentColor) is not { } accent || Color(input.BackgroundColor) is not { } background
            || Color(input.DarkColor ?? MarketingColors.DefaultDark) is not { } dark || Color(input.TextColor ?? MarketingColors.DefaultText) is not { } textColor)
            return ("Choose valid colours.", null);

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var blocks = new List<MarketingBlock>(input.Blocks.Count);
        for (var i = 0; i < input.Blocks.Count; i++)
        {
            var b = input.Blocks[i];
            var at = $"Block {i + 1}";
            if (b?.Id is null || !IsId(b.Id) || !ids.Add(b.Id)) return ($"{at} has no valid id.", null);
            if (b.Type is null || !MarketingBlockTypes.All.Contains(b.Type)) return ($"{at} has an unknown type.", null);
            if (b.Html is { Length: > MaxHtmlLength }) return ($"{at}: the text is too long.", null);
            if (Line(b.Text) is not { } text || Line(b.Alt) is not { } alt || Line(b.Title) is not { } title || Line(b.Note) is not { } note)
                return ($"{at}: use one line of at most {MaxTextLength} characters.", null);
            if (Url(b.Url) is not { } url) return ($"{at}: enter a complete link, for example https://example.com.", null);
            var maxItems = MarketingBlockTypes.MaxItems(b.Type);
            if (maxItems > 0 && b.Items?.Count > maxItems) return ($"{at} has at most {maxItems} items.", null);
            if (Items(maxItems > 0 ? b.Items : null) is not { } items) return ($"{at}: use one line of at most {MaxTextLength} characters.", null);

            var align = b.Align is "center" or "right" ? b.Align : "left";
            var accented = b.Variant == "accent" ? "accent" : null;
            MarketingBlock clean = b.Type switch
            {
                MarketingBlockTypes.Header => new(b.Id, b.Type, Text: text, ImageId: b.ImageId, Alt: alt, Align: align, Note: note,
                    Size: Math.Clamp(b.Size ?? DefaultLogoWidth, 60, 400), Variant: b.Variant == "inside" ? "inside" : null),
                MarketingBlockTypes.Heading => new(b.Id, b.Type, Text: text, Align: align, Variant: accented),
                MarketingBlockTypes.Text => new(b.Id, b.Type, Html: MarketingHtml.Sanitize(b.Html), Align: align),
                MarketingBlockTypes.Callout => new(b.Id, b.Type, Text: text, Html: MarketingHtml.Sanitize(b.Html)),
                MarketingBlockTypes.Facts or MarketingBlockTypes.Steps or MarketingBlockTypes.Columns => new(b.Id, b.Type, Items: items),
                MarketingBlockTypes.Image => new(b.Id, b.Type, ImageId: b.ImageId, Alt: alt, Url: url, Align: align,
                    Size: Math.Clamp(b.Size ?? 100, 10, 100)),
                MarketingBlockTypes.ImageText => new(b.Id, b.Type, Html: MarketingHtml.Sanitize(b.Html), ImageId: b.ImageId,
                    Alt: alt, Side: b.Side == "right" ? "right" : "left"),
                MarketingBlockTypes.Button => new(b.Id, b.Type, Text: text, Url: url, Align: align),
                MarketingBlockTypes.Ticket => new(b.Id, b.Type, Text: text, Align: align, QueueId: b.QueueId, Title: title, Note: note),
                MarketingBlockTypes.Spacer => new(b.Id, b.Type, Size: Math.Clamp(b.Size ?? 24, 8, 120)),
                _ => new(b.Id, b.Type, Variant: accented),
            };
            blocks.Add(clean with { Tone = MarketingTones.Clean(b.Tone) });
        }
        return (null, new MarketingDesign(accent, background, blocks, dark, textColor));
    }

    public static IReadOnlyList<Guid> ImageIds(MarketingDesign design)
        => design.Blocks.Where(b => b.ImageId is not null).Select(b => b.ImageId!.Value).Distinct().ToList();

    internal static bool IsId(string id) => IdPattern().IsMatch(id);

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

    internal static string? Color(string? input)
        => input is not null && ColorPattern().IsMatch(input) ? input.ToLowerInvariant() : null;

    /// Null when a text does not fit; an unknown icon is left out.
    private static IReadOnlyList<MarketingItem>? Items(IReadOnlyList<MarketingItem>? input)
    {
        var items = new List<MarketingItem>();
        foreach (var item in input ?? [])
        {
            if (Line(item?.Title) is not { } title || Line(item?.Text) is not { } text) return null;
            items.Add(new MarketingItem(MarketingIcons.IsKnown(item!.Icon) ? item.Icon : null, title, text));
        }
        return items;
    }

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
