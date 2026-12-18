using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Servicedesk.Api.Marketing;
using Servicedesk.Api.Tests.Database;
using Servicedesk.Api.Tests.TestInfrastructure;
using Servicedesk.Infrastructure.Marketing;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace Servicedesk.Api.Tests;

/// The texts and the mail of a sign-up form, the choices of an A/B test, and
/// what the public sign-up endpoints answer to a stranger.
public sealed class MarketingFormTests : IClassFixture<SharedHostFixture>
{
    private readonly SharedHostFixture _hosts;

    public MarketingFormTests(SharedHostFixture hosts) => _hosts = hosts;

    private static readonly MarketingFormTexts Texts = MarketingSignupDbTests.Texts;

    [Fact]
    public void Texts_are_trimmed_and_required()
    {
        Assert.Equal(Texts, MarketingFormTexts.Clean(Texts with { Title = "  Our newsletter " }).Texts);
        Assert.NotNull(MarketingFormTexts.Clean(Texts with { Intro = "", Consent = null! }).Texts);
        Assert.Equal("Mail button is required.", MarketingFormTexts.Clean(Texts with { MailButton = " " }).Error);
        Assert.Equal("Title: at most 120 characters.", MarketingFormTexts.Clean(Texts with { Title = new string('x', 121) }).Error);
        Assert.Equal("Mail subject must be a single line.", MarketingFormTexts.Clean(Texts with { MailSubject = "a\nBcc: b@example.com" }).Error);
        Assert.NotNull(MarketingFormTexts.Clean(null).Error);
    }

    [Fact]
    public void The_confirmation_mail_shows_the_texts_as_text_and_has_no_unsubscribe_link()
    {
        var content = (Texts with { MailText = "Hello <b>you</b>\nBye" }).Mail("https://desk.example.com/subscribe/confirm/tok");
        var footer = new MarketingFooter("Example BV", "", null, Texts.MailReason);
        var html = MarketingRenderer.Html(content, new MarketingRecipient("ann@example.com", "", "", ""), footer, _ => null);
        Assert.Contains("&lt;b&gt;you&lt;/b&gt;", html);
        Assert.Contains("href=\"https://desk.example.com/subscribe/confirm/tok\"", html);
        Assert.Contains(Texts.MailReason, html);
        Assert.DoesNotContain("mail-preferences", html);
    }

    [Theory]
    [InlineData("Other", 20, 24, "Clicks", false)]
    [InlineData("Subject", 5, 24, "Clicks", false)]
    [InlineData("Subject", 101, 24, "Clicks", false)]
    [InlineData("Subject", 20, 0, "Clicks", false)]
    [InlineData("Subject", 20, 169, "Clicks", false)]
    [InlineData("Subject", 20, 24, "Luck", false)]
    [InlineData("Template", 100, 168, "Opens", true)]
    public void A_test_has_fixed_choices(string kind, int percent, int hours, string by, bool ok)
        => Assert.Equal(ok, MarketingMailingTests.Input(new MarketingTestInput(kind, "B", Guid.NewGuid(), percent, hours, by)).Test is not null);

    private static readonly MarketingForm Form = new(Guid.NewGuid(), "Internal name", Guid.NewGuid(), [Guid.NewGuid()], true, false, true, Texts, 3, 4, default);

    /// A host with one form and no reachable database.
    private HttpClient Client() => _hosts.Host("marketing-form", builder => builder.ConfigureServices(services =>
    {
        services.RemoveAll<NpgsqlDataSource>();
        services.AddSingleton(NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Database=none;Username=none;Timeout=1"));
        services.RemoveAll<IMarketingFormRepository>();
        services.AddSingleton(Fake<IMarketingFormRepository>.Create((m, args) => m.Name switch
        {
            nameof(IMarketingFormRepository.GetAsync) => Task.FromResult((Guid)args![0]! == Form.Id ? Form : null),
            _ => throw new NotSupportedException(m.Name),
        }));
    })).CreateClient();

    [Fact]
    public async Task The_public_form_needs_no_session_and_shows_only_its_texts()
    {
        var client = Client();
        var body = await client.GetStringAsync($"/api/marketing-forms/{Form.Id}");
        Assert.Contains("Our newsletter", body);
        Assert.DoesNotContain("Internal name", body);
        Assert.DoesNotContain(Form.TagIds[0].ToString(), body);
        Assert.DoesNotContain("Yes, subscribe me", body);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/marketing-forms/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task Wrong_input_is_refused_and_a_robot_gets_the_normal_answer()
    {
        var client = Client();
        var url = $"/api/marketing-forms/{Form.Id}";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(url, new { email = "ann" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(url, new { email = "ann@example.com", firstName = new string('x', 500) })).StatusCode);
        // Nothing is stored: the database of this host can't be reached.
        var robot = await client.PostAsJsonAsync(url, new { email = "ann@example.com", website = "https://example.com" });
        Assert.Equal(HttpStatusCode.OK, robot.StatusCode);
        Assert.Contains("Check your mail.", await robot.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    public async Task A_wrong_link_is_not_found(string method)
        => Assert.Equal(HttpStatusCode.NotFound, (await Client().SendAsync(new HttpRequestMessage(new HttpMethod(method), "/api/marketing-signups/nonsense"))).StatusCode);
}
