using System.Net;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Servicedesk.Infrastructure.Marketing;
using Servicedesk.Infrastructure.Security;
using Xunit;

namespace Servicedesk.Api.Tests;

/// Reading the page a user names: this server must never be talked into
/// opening something on its own network.
public sealed class MarketingPageReaderTests
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.1.2.3")]
    [InlineData("172.20.0.5")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.169.254")]
    [InlineData("100.100.1.1")]
    [InlineData("0.0.0.0")]
    [InlineData("224.0.0.1")]
    [InlineData("::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("fe80::1")]
    [InlineData("fd00::1")]
    [InlineData("2002:7f00:1::")]
    [InlineData("64:ff9b::7f00:1")]
    public void Internal_addresses_are_never_public(string ip) => Assert.False(PublicHttp.IsPublic(IPAddress.Parse(ip)));

    [Theory]
    [InlineData("1.1.1.1")]
    [InlineData("172.32.0.1")]
    [InlineData("2606:4700::1111")]
    public void Internet_addresses_are(string ip) => Assert.True(PublicHttp.IsPublic(IPAddress.Parse(ip)));

    [Theory]
    [InlineData("http://example.com/")]
    [InlineData("https://example.com:8443/")]
    [InlineData("https://user:pw@example.com/")]
    [InlineData("https://127.0.0.1/")]
    [InlineData("https://[::1]/")]
    [InlineData("https://2130706433/")]
    [InlineData("ftp://example.com/")]
    [InlineData("example.com")]
    public async Task Refuses_an_address_without_any_request(string url)
    {
        var handler = new FakeSite();
        await Assert.ThrowsAsync<MarketingPageException>(() => Reader(handler).ReadAsync(url, default));
        Assert.Empty(handler.Asked);
    }

    [Fact]
    public async Task A_name_that_leads_to_this_machine_is_refused_at_the_connection()
    {
        using var client = new HttpClient(PublicHttp.CreateHandler());
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync("https://localhost/"));
        Assert.Contains("public internet", ex.ToString());
    }

    [Fact]
    public async Task A_redirect_to_an_internal_address_is_not_followed()
    {
        var handler = new FakeSite { ["https://example.com/a"] = Redirect("https://169.254.169.254/latest"), ["https://example.com/b"] = Redirect("http://example.com/c") };
        await Assert.ThrowsAsync<MarketingPageException>(() => Reader(handler).ReadAsync("https://example.com/a", default));
        await Assert.ThrowsAsync<MarketingPageException>(() => Reader(handler).ReadAsync("https://example.com/b", default));
        Assert.Equal(["https://example.com/a", "https://example.com/b"], handler.Asked);
    }

    [Fact]
    public async Task Reads_the_article_once_and_opens_none_of_its_links()
    {
        var handler = new FakeSite
        {
            ["https://example.com/old"] = Redirect("/news"),
            ["https://example.com/news"] = Html("""
                <html><head><title>Site</title><meta property="og:title" content="Our news"><meta property="og:image" content="/logo.png"></head><body>
                <nav>Menu</nav><article><h1>Our news</h1><p>The service stops on <b>2 January</b>.</p><script>evil()</script>
                <p>Read <a href="https://example.com/other">this</a> as well, and tell everyone about it in time.</p>
                <img src="photo.jpg" alt="A photo"><img src="http://example.com/plain.jpg"><img src="https://10.0.0.1/x.png"><img src="icon.svg"><img src="dot.png" width="1">
                </article><footer>Footer</footer></body></html>
                """),
        };
        var reader = Reader(handler);
        var page = await reader.ReadAsync("https://example.com/old", default);
        Assert.Equal(("https://example.com/old", "Our news"), (page.Url, page.Title));
        Assert.Contains("The service stops on 2 January.\n", page.Text);
        foreach (var other in new[] { "Menu", "evil", "Footer" }) Assert.DoesNotContain(other, page.Text);
        Assert.Equal(["https://example.com/logo.png", "https://example.com/photo.jpg"], page.ImageUrls.Select(i => i.Url));

        await reader.ReadAsync("https://example.com/old", default);
        Assert.Equal(["https://example.com/old", "https://example.com/news"], handler.Asked);
    }

    [Fact]
    public async Task Only_real_pictures_of_the_page_are_returned()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52];
        var handler = new FakeSite
        {
            ["https://example.com/1.png"] = () => Bytes(png, "image/png"),
            ["https://example.com/2.png"] = () => Bytes(Encoding.UTF8.GetBytes("<html><script>x</script></html>"), "image/png"),
            ["https://example.com/3.png"] = () => Bytes(new byte[3 * 1024 * 1024], "image/png"),
        };
        var page = new MarketingPage("https://example.com/", "t", "", "x", Enumerable.Range(1, 4).Select(i => new MarketingPageImage($"https://example.com/{i}.png", $"{i}")).ToList());
        Assert.Equal("1", Assert.Single(await Reader(handler).PicturesAsync(page, default)).Alt);
    }

    [Fact]
    public async Task Says_why_a_page_can_not_be_used()
    {
        var handler = new FakeSite
        {
            ["https://example.com/pdf"] = () => Bytes([1], "application/pdf"),
            ["https://example.com/app"] = Html("<html><body><div id=root></div></body></html>"),
            ["https://example.com/big"] = () => Bytes(new byte[4 * 1024 * 1024], "text/html"),
        };
        async Task<string> Why(string path) => (await Assert.ThrowsAsync<MarketingPageException>(() => Reader(handler).ReadAsync("https://example.com/" + path, default))).Message;
        Assert.Contains("not a web page", await Why("pdf"));
        Assert.Contains("no text", await Why("app"));
        Assert.Contains("too large", await Why("big"));
        Assert.Contains("404", await Why("missing"));
    }

    private static MarketingPageReader Reader(FakeSite site) => new(site, new MemoryCache(new MemoryCacheOptions()));
    private static Func<HttpResponseMessage> Redirect(string to) => () => new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri(to, UriKind.RelativeOrAbsolute) } };
    private static Func<HttpResponseMessage> Html(string html) => () => new HttpResponseMessage { Content = new StringContent(html, Encoding.UTF8, "text/html") };
    private static HttpResponseMessage Bytes(byte[] bytes, string type) => new() { Content = new ByteArrayContent(bytes) { Headers = { ContentType = new(type) } } };

    private sealed class FakeSite : HttpMessageHandler, IHttpClientFactory
    {
        private readonly Dictionary<string, Func<HttpResponseMessage>> _pages = [];
        public List<string> Asked { get; } = [];
        public Func<HttpResponseMessage> this[string url] { set => _pages[url] = value; }
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (Asked) Asked.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(_pages.TryGetValue(request.RequestUri!.AbsoluteUri, out var make) ? make() : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
