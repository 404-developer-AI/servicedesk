using System.Text;
using System.Text.Json.Nodes;
using Servicedesk.Api.Tests.TestInfrastructure;
using Servicedesk.Infrastructure.Integrations.Claude;
using Servicedesk.Infrastructure.Marketing;
using Servicedesk.Infrastructure.Secrets;
using Servicedesk.Infrastructure.Settings;
using Xunit;

namespace Servicedesk.Api.Tests;

/// The mail designer without a database: what a design may contain, how it
/// turns into a mail, and what the AI help may send and change.
public sealed class MarketingDesignTests
{
    private static readonly MarketingFooter Footer = new("Example BV\nStreet 1", "Unsubscribe", "https://desk.example.com/mail-preferences/t0", "Service reason");
    private static readonly MarketingRecipient Ann = new("ann@example.com", "Ann <b>", "", "");

    private static MarketingContent Content(params MarketingBlock[] blocks)
        => new("Hi {{first_name}}", "Preview", null, MarketingDesigns.Clean(new MarketingDesign("#007A87", "#f4f5f7", blocks)).Design!);

    private static string Html(MarketingContent c, MarketingFooter? footer = null, bool preview = false)
        => MarketingRenderer.Html(c, Ann, footer ?? Footer, id => $"cid:{id:N}", preview);

    // ---- design -------------------------------------------------------------

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,x")]
    [InlineData("/relative")]
    [InlineData("example.com")]
    [InlineData("https://")]
    public void Refuses_a_link_that_does_not_work_in_a_mail(string url)
        => Assert.NotNull(MarketingDesigns.Clean(new MarketingDesign("#007a87", "#ffffff", [new("b", "button", Text: "Go", Url: url)])).Error);

    [Fact]
    public void Refuses_unknown_blocks_double_ids_and_bad_colours()
    {
        static string? Error(string color, params MarketingBlock[] blocks) => MarketingDesigns.Clean(new MarketingDesign(color, "#ffffff", blocks)).Error;
        Assert.Null(Error("#007a87", new MarketingBlock("a", "divider")));
        Assert.NotNull(Error("#007a87", new MarketingBlock("a", "script")));
        Assert.NotNull(Error("#007a87", new MarketingBlock("a", "divider"), new MarketingBlock("a", "divider")));
        Assert.NotNull(Error("#007a87", new MarketingBlock("a\" onload=\"x", "divider")));
        Assert.NotNull(Error("red;background:url(x)", new MarketingBlock("a", "divider")));
        Assert.NotNull(Error("#007a87", Enumerable.Range(0, MarketingDesigns.MaxBlocks + 1).Select(i => new MarketingBlock($"b{i}", "divider")).ToArray()));
        Assert.NotNull(MarketingDesigns.Clean(null).Error);
    }

    [Fact]
    public void Rich_text_keeps_only_simple_markup_and_absolute_links()
    {
        var html = MarketingHtml.Sanitize(
            "<p onclick=\"x()\" style=\"color:red\">Hi <strong>you</strong></p><script>alert(1)</script><img src=\"https://x.example/p.gif\">"
            + "<a href=\"javascript:x()\">a</a><a href=\"/local\">b</a><a href=\"https://example.com/ok\">c</a>");
        Assert.Contains("<p>Hi <strong>you</strong></p>", html);
        Assert.Contains("<a href=\"https://example.com/ok\">c</a>", html);
        foreach (var bad in new[] { "onclick", "style", "script>", "<img", "javascript", "/local" }) Assert.DoesNotContain(bad, html);
    }

    // ---- rendering ----------------------------------------------------------

    [Fact]
    public void Values_of_a_recipient_are_text_never_markup()
    {
        var c = Content(new MarketingBlock("h", "heading", Text: "Hi {{first_name}}"), new MarketingBlock("t", "text", Html: "<p>Dear {{first_name}}</p>"));
        var html = Html(c);
        Assert.DoesNotContain("Ann <b>", html);
        Assert.Equal(3, html.Split("Ann &lt;b&gt;").Length - 1);
        Assert.Contains("Dear Ann <b>", MarketingRenderer.Text(c, Ann, Footer));
    }

    [Theory]
    [InlineData("{{first_name|customer}}", "customer")]
    [InlineData("{{ first_name | dear customer }}", "dear customer")]
    [InlineData("{{first_name}}", "")]
    [InlineData("{{email}}", "info@example.com")]
    [InlineData("{{phone}}", "{{phone}}")]
    public void Placeholders_use_the_fallback_when_the_field_is_empty(string text, string expected)
        => Assert.Equal(expected, MarketingPlaceholders.Fill(text, MarketingRecipient.Nameless));

    [Fact]
    public void Marketing_mail_links_to_the_preferences_and_service_mail_never_does()
    {
        var c = Content(new MarketingBlock("t", "text", Html: "<p>Text</p>"));
        Assert.Contains("href=\"https://desk.example.com/mail-preferences/t0\"", Html(c));
        Assert.Contains("Example BV<br>Street 1", Html(c));

        var service = Footer with { PreferencesUrl = null };
        Assert.DoesNotContain("Unsubscribe", Html(c, service));
        Assert.Contains("Service reason", Html(c, service));
        Assert.DoesNotContain("mail-preferences", MarketingRenderer.Text(c, Ann, service));
    }

    [Fact]
    public void Only_the_preview_marks_the_blocks()
    {
        var c = Content(new MarketingBlock("block1", "image", Url: "https://example.com/a?b=1&c=2"));
        Assert.Contains("data-block=\"block1\"", Html(c, preview: true));
        Assert.Contains("No image chosen yet", Html(c, preview: true));
        Assert.DoesNotContain("data-block", Html(c));
        Assert.DoesNotContain("No image chosen yet", Html(c));
        Assert.Contains("https://example.com/a?b=1&amp;c=2", Html(c));
    }

    [Fact]
    public void The_plain_text_part_has_lists_links_and_the_footer()
    {
        var c = Content(
            new MarketingBlock("t", "text", Html: "<p>See <a href=\"https://example.com/x\">this</a></p><ol><li><p>One</p></li><li><p>Two</p></li></ol>"),
            new MarketingBlock("b", "button", Text: "Read more", Url: "https://example.com/y"));
        var text = MarketingRenderer.Text(c, Ann, Footer).Replace("\r\n", "\n");
        Assert.Contains("See this (https://example.com/x)", text);
        Assert.Contains("1. One\n2. Two", text);
        Assert.Contains("Read more: https://example.com/y", text);
        Assert.EndsWith("Unsubscribe: https://desk.example.com/mail-preferences/t0", text);
    }

    [Theory]
    [InlineData("#000000", "#ffffff")]
    [InlineData("#007a87", "#ffffff")]
    [InlineData("#ffffff", "#1f2933")]
    [InlineData("#ffe066", "#1f2933")]
    public void Button_text_stays_readable_on_any_colour(string background, string expected)
        => Assert.Equal(expected, MarketingColors.ReadableOn(background));

    // ---- MIME ---------------------------------------------------------------

    [Fact]
    public void Images_travel_inside_the_mail()
    {
        var mail = new MarketingMail("news@example.com", "", "ann@example.com", "Hi", "<img src=\"cid:i1@marketing\">", "Hi", null,
            [new MarketingMailImage("i1@marketing", "image/png", [1, 2, 3])]);
        var text = Encoding.ASCII.GetString(MarketingMime.Build(mail));
        Assert.Contains("multipart/related", text[..text.IndexOf("\r\n\r\n", StringComparison.Ordinal)]);
        Assert.Contains("Content-ID: <i1@marketing>", text);
        Assert.Contains("\r\n\r\nAQID\r\n", text);
        // A service mail offers no unsubscribe.
        Assert.DoesNotContain("List-Unsubscribe", text);
    }

    // ---- AI -----------------------------------------------------------------

    private static readonly MarketingAiRequest Request = new("improve", "shorter please", "", "Subject", "Pre",
        [new("h1", "heading", "Title"), new("t1", "text", "<p>See <a href=\"https://example.com/a\">this</a></p>")]);

    [Fact]
    public void An_ai_answer_can_only_change_known_blocks_and_brings_no_links()
    {
        var answer = """
            {"subject":"New\nsubject","preheader":"","subjects":[],"items":[
              {"id":"h1","kind":"text","text":"Better title"},
              {"id":"t1","kind":"text","text":"<p onclick='x'>Read <a href=\"https://example.com/a\">this</a> and <a href=\"https://evil.example/\">that</a></p>"},
              {"id":"other","kind":"text","text":"<p>x</p>"}]}
            """;
        var text = MarketingAiService.Parse(answer, Request)!;
        Assert.Equal("New subject", text.Subject);
        Assert.Equal(["h1", "t1"], text.Items.Select(i => i.Id));
        Assert.Equal("heading", text.Items[0].Kind);
        Assert.Equal("<p>Read <a href=\"https://example.com/a\">this</a> and that</p>", text.Items[1].Text);
    }

    [Theory]
    [InlineData("{\"subject\":\"cut of")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{\"subject\":\"\",\"preheader\":\"\",\"items\":[],\"subjects\":[]}")]
    public void An_unusable_ai_answer_is_an_error_not_an_empty_mail(string answer)
        => Assert.Null(MarketingAiService.Parse(answer, Request));

    [Fact]
    public async Task The_ai_gets_the_texts_only_and_the_call_is_logged_as_marketing()
    {
        var (service, api, usage) = Ai(enabled: true);
        var (call, text) = await service.RunAsync(Request, Guid.NewGuid(), default);

        Assert.Equal(ClaudeProposalOutcome.Ok, call.Outcome);
        Assert.Equal("Better", text!.Subject);
        Assert.Contains("shorter please", api.Prompt);
        Assert.Contains("<p>See <a href=", api.Prompt);
        Assert.Contains("House style", api.System);
        Assert.NotNull(api.Schema);
        Assert.Equal("claude-sonnet-5-5", api.Model);
        var row = Assert.Single(usage.Entries);
        Assert.Equal((ClaudeFeatures.Marketing, (Guid?)null), (row.Feature, row.TicketId));
    }

    [Fact]
    public async Task Switched_off_ai_is_never_called()
    {
        var (service, api, _) = Ai(enabled: false);
        var (call, text) = await service.RunAsync(Request, Guid.NewGuid(), default);
        Assert.Equal(ClaudeProposalOutcome.Disabled, call.Outcome);
        Assert.Null(text);
        Assert.Null(api.Prompt);
        Assert.False(await service.IsReadyAsync(default));
    }

    [Fact]
    public void The_schema_goes_next_to_the_effort()
    {
        var body = ClaudeApiClient.BuildRequestBody("claude-sonnet-5-5", "s", "u", [], 1000, "low", new JsonObject { ["type"] = "object" });
        Assert.Equal("low", (string?)body["output_config"]!["effort"]);
        Assert.Equal("json_schema", (string?)body["output_config"]!["format"]!["type"]);
        Assert.Null(ClaudeApiClient.BuildRequestBody("claude-haiku-4-5", "s", "u", [], 1000, "low")["output_config"]);
    }

    private static (MarketingAiService Service, FakeApi Api, FakeUsage Usage) Ai(bool enabled)
    {
        var settings = new InMemorySettingsService()
            .With(SettingKeys.Claude.Enabled, enabled)
            .With(SettingKeys.Claude.ZeroDataRetentionConfirmed, true)
            .With(SettingKeys.Claude.DefaultMonthlyBudgetEurCents, 1000)
            .With(SettingKeys.Marketing.AiHouseStyle, "Informal");
        var secrets = new InMemorySecretStore();
        secrets.Set(ProtectedSecretKeys.ClaudeApiKey, "test-key");
        var (api, usage) = (new FakeApi(), new FakeUsage());
        return (new MarketingAiService(new ClaudeCallRunner(settings, secrets, api, usage), settings, secrets), api, usage);
    }

    private sealed class FakeApi : IClaudeApiClient
    {
        public string? Prompt { get; private set; }
        public string? System { get; private set; }
        public string? Model { get; private set; }
        public JsonObject? Schema { get; private set; }

        public Task<ClaudeApiResult> CreateProposalAsync(string systemPrompt, string userText, IReadOnlyList<ClaudeImageInput> images,
            string auditEventType, string model, string effort, CancellationToken ct, JsonObject? outputSchema = null, int? minTokens = null)
        {
            (System, Prompt, Model, Schema) = (systemPrompt, userText, model, outputSchema);
            return Task.FromResult(new ClaudeApiResult("{\"subject\":\"Better\",\"preheader\":\"\",\"items\":[],\"subjects\":[]}", model, 10, 10, "end_turn", null));
        }

        public Task<ClaudeChatResult> CreateChatTurnAsync(ClaudeChatRequest request, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class FakeUsage : IClaudeUsageStore
    {
        public List<ClaudeUsageEntry> Entries { get; } = [];
        public Task LogAsync(ClaudeUsageEntry entry, CancellationToken ct) { Entries.Add(entry); return Task.CompletedTask; }
        public Task<long> GetMonthSpendMicroEurAsync(Guid userId, DateTime monthStartUtc, CancellationToken ct) => Task.FromResult(0L);
        public Task<int?> GetUserBudgetOverrideCentsAsync(Guid userId, CancellationToken ct) => Task.FromResult<int?>(null);
        public Task SetUserBudgetOverrideCentsAsync(Guid userId, int? cents, CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<ClaudeAgentUsage>> GetAgentMonthlyUsageAsync(DateTime monthStartUtc, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<ClaudeAgentUsage>>([]);
    }
}
