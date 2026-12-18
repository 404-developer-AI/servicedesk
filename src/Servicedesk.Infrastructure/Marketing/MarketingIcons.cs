using System.Security.Cryptography;
using System.Text;

namespace Servicedesk.Infrastructure.Marketing;

/// The built-in icons of the mail designer: one-colour PNGs (mail programs
/// don't show SVG) on a cell that has the colour of the mail. Made by
/// src/Servicedesk.Web/scripts/generate-mail-icons.mjs. Every icon has a
/// fixed image id, so it travels in a mail like an uploaded image.
public static class MarketingIcons
{
    public static readonly IReadOnlyList<string> Names =
    [
        "calendar", "clock", "check", "triangle-alert", "shield-check", "info", "phone", "mail", "globe", "server", "wifi", "search",
        "wrench", "users", "file-text", "lock", "cloud", "monitor", "refresh-cw", "message-circle", "map-pin", "gift", "trending-up", "zap",
    ];

    private static readonly Dictionary<Guid, string> Files = Names
        .SelectMany(n => new[] { $"{n}-light", $"{n}-dark" }).ToDictionary(IdOf);

    public static bool IsKnown(string? name) => name is not null && Names.Contains(name);

    /// The image of an icon in the colour that reads on <paramref name="background"/>.
    public static Guid Id(string name, string background)
        => IdOf($"{name}-{(MarketingColors.ReadableOn(background) == "#ffffff" ? "light" : "dark")}");

    public static bool Has(Guid id) => Files.ContainsKey(id);

    public static byte[]? Read(Guid id)
    {
        if (!Files.TryGetValue(id, out var file)) return null;
        using var stream = typeof(MarketingIcons).Assembly.GetManifestResourceStream($"MarketingIcons.{file}.png")
            ?? throw new InvalidOperationException($"The mail icon {file} is not in the build.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static Guid IdOf(string file) => new(SHA256.HashData(Encoding.UTF8.GetBytes("marketing-icon:" + file)).AsSpan(0, 16));
}
