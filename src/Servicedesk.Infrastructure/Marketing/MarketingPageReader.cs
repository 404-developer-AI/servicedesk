using System.Net;
using System.Text;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Microsoft.Extensions.Caching.Memory;
using Servicedesk.Infrastructure.Security;
using Servicedesk.Infrastructure.Storage;

namespace Servicedesk.Infrastructure.Marketing;

/// What a web page says. <paramref name="ImageUrls"/> are candidates only.
public sealed record MarketingPage(string Url, string Title, string Description, string Text, IReadOnlyList<MarketingPageImage> ImageUrls);

public sealed record MarketingPageImage(string Url, string Alt);

/// A picture of the page, ready to show.
public sealed record MarketingPagePicture(string Alt, string MimeType, byte[] Bytes);

/// The message is for the user.
public sealed class MarketingPageException(string message) : Exception(message);

/// Reads the one web page a user names as the source of a mail. No other page
/// is opened: links on it are never followed, only a redirect of the page
/// itself. Reaches public https addresses only (<see cref="PublicHttp"/>).
public interface IMarketingPageReader
{
    /// Throws <see cref="MarketingPageException"/> when the page can't be used.
    Task<MarketingPage> ReadAsync(string url, CancellationToken ct);
    /// The pictures of the page that can be fetched; the others are left out.
    Task<IReadOnlyList<MarketingPagePicture>> PicturesAsync(MarketingPage page, CancellationToken ct);
}

public sealed class MarketingPageReader : IMarketingPageReader
{
    public const string HttpClientName = "marketing-page";
    private const int MaxRedirects = 4;
    private const int MaxPageBytes = 3 * 1024 * 1024;
    private const int MaxPictureBytes = 2 * 1024 * 1024;
    private const int MaxPictures = 8;
    private const int MaxTextLength = 20_000;
    private const int MinTextLength = 80;
    private static readonly TimeSpan PageTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan PictureTimeout = TimeSpan.FromSeconds(10);
    private static readonly string[] PictureTypes = ["image/png", "image/jpeg", "image/gif", "image/webp"];
    private static readonly HashSet<string> Blocks = new(StringComparer.Ordinal)
        { "p", "div", "section", "article", "li", "ul", "ol", "h1", "h2", "h3", "h4", "h5", "h6", "tr", "table", "blockquote", "br", "dt", "dd", "pre", "figcaption" };

    private readonly IHttpClientFactory _http;
    private readonly IMemoryCache _cache;

    public MarketingPageReader(IHttpClientFactory http, IMemoryCache cache)
    {
        _http = http;
        _cache = cache;
    }

    public async Task<MarketingPage> ReadAsync(string url, CancellationToken ct)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !PublicHttp.IsAllowed(uri))
            throw new MarketingPageException("Enter a public web page that starts with https://.");
        // The mail is made from the page that was just shown, and follow-up
        // wishes don't fetch it again.
        var key = "marketing-page:" + uri.AbsoluteUri;
        if (_cache.TryGetValue(key, out MarketingPage? known)) return known!;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(PageTimeout);
        try
        {
            using var response = await GetAsync(uri, "text/html,application/xhtml+xml", timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw new MarketingPageException($"This page could not be opened (the website answered {(int)response.StatusCode}).");
            if (response.Content.Headers.ContentType?.MediaType is not ("text/html" or "application/xhtml+xml"))
                throw new MarketingPageException("This address is not a web page.");
            var bytes = await BytesAsync(response, MaxPageBytes, timeout.Token) ?? throw new MarketingPageException("This page is too large to read.");
            var page = Parse(uri.AbsoluteUri, response.RequestMessage!.RequestUri!, bytes, response.Content.Headers.ContentType.CharSet);
            if (page.Text.Length < MinTextLength)
                throw new MarketingPageException("This page has no text that can be read. Describe the subject yourself instead.");
            return _cache.Set(key, page, TimeSpan.FromMinutes(15));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new MarketingPageException("This website took too long to answer.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw new MarketingPageException("This page could not be reached. Check the address; only public websites can be read.");
        }
    }

    public async Task<IReadOnlyList<MarketingPagePicture>> PicturesAsync(MarketingPage page, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(PictureTimeout);
        var found = await Task.WhenAll(page.ImageUrls.Select(i => PictureAsync(i, timeout.Token)));
        ct.ThrowIfCancellationRequested();
        return found.OfType<MarketingPagePicture>().DistinctBy(p => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(p.Bytes))).ToList();
    }

    private async Task<MarketingPagePicture?> PictureAsync(MarketingPageImage image, CancellationToken ct)
    {
        try
        {
            using var response = await GetAsync(new Uri(image.Url), "image/png,image/jpeg,image/webp,image/gif", ct);
            if (!response.IsSuccessStatusCode || await BytesAsync(response, MaxPictureBytes, ct) is not { Length: > 0 } bytes) return null;
            // What the bytes are counts, not what the website calls them.
            var type = MimeSniffer.Sniff(bytes.AsSpan(0, Math.Min(bytes.Length, MimeSniffer.SniffWindowBytes)), null, null);
            return PictureTypes.Contains(type) ? new MarketingPagePicture(image.Alt, type, bytes) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or MarketingPageException)
        {
            return null;
        }
    }

    private async Task<HttpResponseMessage> GetAsync(Uri uri, string accept, CancellationToken ct)
    {
        var client = _http.CreateClient(HttpClientName);
        for (var i = 0; i <= MaxRedirects; i++)
        {
            if (!PublicHttp.IsAllowed(uri)) throw new MarketingPageException("This page leads to an address that can't be read.");
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (compatible; Servicedesk)");
            request.Headers.TryAddWithoutValidation("Accept", accept);
            var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308) || response.Headers.Location is not { } next)
            {
                response.RequestMessage ??= request;
                return response;
            }
            response.Dispose();
            uri = new Uri(uri, next);
        }
        throw new MarketingPageException("This page keeps redirecting and can't be read.");
    }

    /// Null when there is more than fits; a stated length is not trusted.
    private static async Task<byte[]?> BytesAsync(HttpResponseMessage response, int max, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > max) return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    internal static MarketingPage Parse(string url, Uri baseUri, byte[] bytes, string? charset = null)
    {
        var parser = new HtmlParser();
        using var document = Charset(charset) is { } encoding
            ? parser.ParseDocument(encoding.GetString(bytes)) : parser.ParseDocument(new MemoryStream(bytes));

        string Meta(params string[] names) => names
            .Select(n => document.QuerySelector($"meta[property=\"{n}\"], meta[name=\"{n}\"]")?.GetAttribute("content"))
            .Select(v => OneLine(v, 300)).FirstOrDefault(v => v.Length > 0) ?? "";
        var title = new[] { Meta("og:title"), OneLine(document.QuerySelector("h1")?.TextContent, 300), OneLine(document.Title, 300) }
            .FirstOrDefault(t => t.Length > 0) ?? baseUri.Host;

        // The sharing image first: it is chosen to represent the page.
        var images = new List<MarketingPageImage>();
        void Add(string? src, string? alt)
        {
            if (string.IsNullOrWhiteSpace(src) || !Uri.TryCreate(baseUri, src.Trim(), out var image) || !PublicHttp.IsAllowed(image)
                || image.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
                || images.Count >= MaxPictures || images.Any(i => i.Url == image.AbsoluteUri)) return;
            images.Add(new MarketingPageImage(image.AbsoluteUri, OneLine(alt, MarketingDesigns.MaxTextLength)));
        }
        Add(Meta("og:image", "twitter:image"), title);

        foreach (var el in document.QuerySelectorAll("script, style, noscript, template, svg, iframe, nav, footer, form, dialog, [hidden], [aria-hidden=true]").ToList())
            el.Remove();
        var main = document.QuerySelector("article") ?? document.QuerySelector("main") ?? document.Body;
        foreach (var img in main?.QuerySelectorAll("img") ?? Enumerable.Empty<IElement>())
            if (!int.TryParse(img.GetAttribute("width"), out var width) || width >= 100)
                Add(img.GetAttribute("src") ?? img.GetAttribute("data-src"), img.GetAttribute("alt"));

        var text = new StringBuilder();
        if (main is not null) Write(main, text);
        var lines = text.ToString().Split('\n').Select(l => OneLine(l, MaxTextLength)).Where(l => l.Length > 0);
        var body = string.Join('\n', lines);
        return new MarketingPage(url, title, Meta("og:description", "description"), body.Length <= MaxTextLength ? body : body[..MaxTextLength], images);
    }

    private static void Write(INode node, StringBuilder sb)
    {
        foreach (var child in node.ChildNodes)
        {
            if (child is IText text) sb.Append(text.Data.ReplaceLineEndings(" "));
            else if (child is IElement el)
            {
                var block = Blocks.Contains(el.LocalName);
                if (block) sb.Append('\n');
                Write(el, sb);
                if (block) sb.Append('\n');
            }
        }
    }

    private static Encoding? Charset(string? name)
    {
        try { return string.IsNullOrWhiteSpace(name) ? null : Encoding.GetEncoding(name.Trim('"', '\'', ' ')); }
        catch (ArgumentException) { return null; } // the parser then finds out itself
    }

    private static string OneLine(string? value, int max)
    {
        var line = string.Join(' ', (value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= max ? line : line[..max].TrimEnd();
    }
}
