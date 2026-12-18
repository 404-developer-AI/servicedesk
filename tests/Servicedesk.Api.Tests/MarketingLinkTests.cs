using System.Net;
using System.Net.Http.Json;
using Servicedesk.Api.Tests.TestInfrastructure;
using Servicedesk.Infrastructure.Marketing;
using Xunit;

namespace Servicedesk.Api.Tests;

/// The links in a marketing mail: which lead through this server, where a
/// click may go, and what the public endpoints answer to a stranger.
public sealed class MarketingLinkTests : IClassFixture<SharedHostFixture>
{
    private const string Base = "https://desk.example.com";
    private static readonly MarketingRecipient Ann = new("ann@example.com", "Ann", "", "");
    private static readonly MarketingFooter Footer = new("Example BV", "Unsubscribe", Base + "/mail-preferences/t0", "");
    private static readonly MarketingTracking All = new(true, true);

    private readonly SharedHostFixture _hosts;

    public MarketingLinkTests(SharedHostFixture hosts) => _hosts = hosts;

    private static readonly MarketingContent Content = new("News", "", null, MarketingDesigns.Clean(new MarketingDesign("#007a87", "#f4f5f7",
    [
        new("b", "button", Text: "Read more", Url: "https://example.com/news?a=1&b=2"),
        new("t", "text", Html: "<p><a href=\"https://example.com/shop\">Shop</a> <a href=\"mailto:info@example.com\">Mail</a> <a href=\"https://example.com/x\">https://example.com/x</a></p>"),
        new("k", "ticket", Text: "Call me", QueueId: Guid.NewGuid(), Title: "Call back", Note: "We call you."),
    ])).Design!);

    private static string Html(MarketingMailLinks? links) => MarketingRenderer.Html(Content, Ann, Footer, _ => null, links: links);

    [Fact]
    public void Only_web_links_are_measured_and_never_the_unsubscribe_link()
    {
        var html = Html(new MarketingMailLinks(Base, "tok", All));
        Assert.Contains("/api/marketing-links/tok/open.gif", html);
        Assert.DoesNotContain("https://example.com/news", html);
        Assert.DoesNotContain("href=\"https://example.com/shop\"", html);
        Assert.Contains("mailto:info@example.com", html);
        // A text that is an address keeps its own link, else filters see phishing.
        Assert.Contains("href=\"https://example.com/x\"", html);
        Assert.Contains("href=\"https://desk.example.com/mail-preferences/t0\"", html);
        Assert.DoesNotContain("/mail-ticket/", html);

        var text = MarketingRenderer.Text(Content, Ann, Footer, new MarketingMailLinks(Base, "tok", All));
        Assert.DoesNotContain("https://example.com/news", text);
        Assert.Contains("Call me: " + Base + "/api/marketing-links/tok/", text);
    }

    [Fact]
    public void Without_measuring_the_links_stay_as_written_and_a_ticket_button_still_works()
    {
        var html = Html(new MarketingMailLinks(Base, "tok", new MarketingTracking(false, false)));
        Assert.Contains("https://example.com/news?a=1&amp;b=2", html);
        Assert.DoesNotContain("marketing-links", html);
        Assert.Contains(Base + "/mail-ticket/tok/k", html);

        var test = Html(new MarketingMailLinks(Base, null, All));
        Assert.DoesNotContain("marketing-links", test);
        Assert.Contains(Base + "/mail-ticket/test/k", test);

        Assert.True(MarketingMailLinks.NeedsToken(Content.Design, new MarketingTracking(false, false)));
        Assert.False(MarketingMailLinks.NeedsToken(Content.Design with { Blocks = [] }, new MarketingTracking(false, false)));
    }

    [Fact]
    public void A_click_leads_only_to_a_link_of_the_mail()
    {
        var url = new MarketingMailLinks(Base, "tok", All).Url("https://example.com/news?a=1&b=2");
        Assert.Equal("https://example.com/news?a=1&b=2", MarketingMailLinks.Find(Content.Design, url.Split('/')[^1])?.Target);
        var foreign = new MarketingMailLinks(Base, "tok", All).Url("https://evil.example/");
        Assert.Null(MarketingMailLinks.Find(Content.Design, foreign.Split('/')[^1]));
        var ticket = new MarketingMailLinks(Base, "tok", All).Ticket("k");
        Assert.Equal("k", MarketingMailLinks.Find(Content.Design, ticket.Split('/')[^1])?.BlockId);
        Assert.Null(MarketingMailLinks.Find(Content.Design, "https://evil.example/"));
    }

    [Theory]
    [InlineData("GET", "/0123456789abcdef", HttpStatusCode.NotFound)]
    [InlineData("GET", "/ticket/k", HttpStatusCode.NotFound)]
    [InlineData("POST", "/ticket/k", HttpStatusCode.NotFound)]
    [InlineData("GET", "/open.gif", HttpStatusCode.OK)]
    public async Task A_stranger_learns_nothing(string method, string suffix, HttpStatusCode expected)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), "/api/marketing-links/not-a-real-token" + suffix);
        if (method == "POST") request.Content = JsonContent.Create(new { message = "Hi" });
        var response = await _hosts.UnreachableDb.CreateClient().SendAsync(request);
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(suffix == "/open.gif" ? "cross-origin" : "same-origin", response.Headers.GetValues("Cross-Origin-Resource-Policy").Single());
    }
}
