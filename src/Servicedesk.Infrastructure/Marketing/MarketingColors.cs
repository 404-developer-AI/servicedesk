using System.Globalization;

namespace Servicedesk.Infrastructure.Marketing;

/// The background a block stands on. White is stored as null.
public static class MarketingTones
{
    public const string Light = "light";
    public const string Dark = "dark";
    public const string Accent = "accent";

    public static string? Clean(string? tone) => tone is Light or Dark or Accent ? tone : null;
}

/// The colours on one background, always readable on it.
public sealed record MarketingPalette(string Background, string Text, string Link, string Soft, string Line, string Button);

/// Colour arithmetic of a mail. Mail programs know no transparency or
/// variables, so every shade is worked out here.
public static class MarketingColors
{
    public const string DefaultAccent = "#007a87";
    public const string DefaultDark = "#1f2933";
    public const string DefaultText = "#1f2933";
    public const string DefaultBackground = "#f2f4f5";
    private const string White = "#ffffff";
    private const string NearBlack = "#1f2933";
    /// WCAG AA for normal text.
    private const double Readable = 4.5;

    public static MarketingPalette Of(MarketingDesign d, string? tone)
    {
        var dark = d.DarkColor ?? DefaultDark;
        var background = tone switch
        {
            MarketingTones.Light => Mix(d.AccentColor, White, 0.07),
            MarketingTones.Dark => dark,
            MarketingTones.Accent => d.AccentColor,
            _ => White,
        };
        var wanted = d.TextColor ?? DefaultText;
        var text = tone is MarketingTones.Dark or MarketingTones.Accent || Contrast(wanted, background) < Readable ? ReadableOn(background) : wanted;
        // A bright accent is fine as a surface, but not as small text on white.
        var link = Contrast(d.AccentColor, background) >= Readable ? d.AccentColor
            : Contrast(dark, background) >= Readable ? dark : text;
        return new MarketingPalette(background, text, link,
            Soft: tone is null ? Mix(d.AccentColor, White, 0.07) : tone == MarketingTones.Light ? White : Mix(text, background, 0.1),
            Line: Mix(text, background, 0.18),
            Button: tone == MarketingTones.Accent ? dark : d.AccentColor);
    }

    /// White or near-black, whichever reads best on the colour (WCAG luminance).
    public static string ReadableOn(string hex) => Contrast(White, hex) >= Contrast(NearBlack, hex) ? White : NearBlack;

    public static double Contrast(string a, string b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    /// <paramref name="share"/> of the first colour in the second.
    internal static string Mix(string color, string into, double share)
        => "#" + string.Concat(new[] { 1, 3, 5 }.Select(at =>
            ((int)Math.Round(Part(color, at) * share + Part(into, at) * (1 - share))).ToString("x2", CultureInfo.InvariantCulture)));

    private static double Luminance(string hex)
    {
        double Channel(int at)
        {
            var c = Part(hex, at) / 255d;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
    }

    private static int Part(string hex, int at) => int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}
