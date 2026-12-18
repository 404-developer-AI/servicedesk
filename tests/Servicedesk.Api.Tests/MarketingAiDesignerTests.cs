using System.Text.Json.Nodes;
using Servicedesk.Infrastructure.Marketing;
using Xunit;

namespace Servicedesk.Api.Tests;

/// The AI as designer: what it gets to see, and what its answer can and can't
/// do. Links, images and colours come from the user, never from the AI.
public sealed class MarketingAiDesignerTests
{
    private static readonly Guid Logo = Guid.NewGuid();
    private static readonly Guid Photo = Guid.NewGuid();
    private static readonly MarketingBrand Brand = new(Logo, false, "Example BV", "#00afff", "#000028", "#0f0f0f", "#ffffff");
    private static readonly MarketingPage Page = new("https://example.com/news?a=1&b=2", "Our news", "Short", "The service stops on 2 January.", []);

    private static MarketingAiDesignRequest Request(string briefing = "Ask for approval, see https://example.com/plan", string wish = "",
        MarketingContent? current = null, MarketingPage? page = null, bool link = true)
        => new(briefing, wish, "", current, page, link, [Photo]);

    private static MarketingContent? Parse(string blocks, MarketingAiDesignRequest? request = null, string extra = "")
    {
        var r = request ?? Request();
        return MarketingAiDesigner.Parse($$"""{"subject":"Subject","preheader":"Pre","pageLinkText":"Read more"{{extra}},"blocks":[{{blocks}}]}""",
            r, Brand, MarketingAiDesigner.Names(r, Brand, new HashSet<Guid> { Photo }));
    }

    private const string Ticket = """{"id":"t","type":"ticket","text":"I agree","title":"Approval","note":"Thanks"}""";

    [Fact]
    public void The_answer_becomes_a_valid_design_in_the_company_look()
    {
        var design = Parse("""
            {"id":"h","type":"header","text":"Title","image":"nonsense"},
            {"id":"f","type":"facts","tone":"light","items":[{"icon":"calendar","title":"2 January","text":"Last day"},{"title":"","text":""}]},
            {"id":"i","type":"imageText","image":"image1","side":"right","html":"<p onclick='x'>Hi</p>","alt":"A photo"}
            """)!.Design;
        Assert.Equal(("#00afff", "#000028", "#0f0f0f", "#ffffff"), (design.AccentColor, design.DarkColor, design.TextColor, design.BackgroundColor));
        // The logo is placed by us, whatever the AI says about it.
        Assert.Equal((Logo, "Example BV"), (design.Blocks[0].ImageId!.Value, design.Blocks[0].Alt));
        Assert.Equal("light", design.Blocks[1].Tone);
        Assert.Equal(new MarketingItem("calendar", "2 January", "Last day"), Assert.Single(design.Blocks[1].Items!));
        Assert.Equal((Photo, "right", "<p>Hi</p>"), (design.Blocks[2].ImageId!.Value, design.Blocks[2].Side, design.Blocks[2].Html));
    }

    /// The API refuses a schema with many optional fields, which a stand-in
    /// for the AI service does not show.
    [Fact]
    public void The_answer_format_has_no_optional_fields()
    {
        static void Check(JsonObject node)
        {
            if (node["properties"] is JsonObject fields)
            {
                Assert.Equal(fields.Select(f => f.Key), node["required"]!.AsArray().Select(r => r!.GetValue<string>()));
                foreach (var f in fields) Check(f.Value!.AsObject());
            }
            if (node["items"] is JsonObject items) Check(items);
        }
        Check(MarketingAiDesigner.Schema());
    }

    [Fact]
    public void Empty_fields_mean_not_used()
    {
        const string rest = "\"note\":\"\",\"title\":\"\",\"tone\":\"\",\"align\":\"\",\"variant\":\"\",\"side\":\"\",\"image\":\"\",\"alt\":\"\",\"url\":\"\"";
        var design = Parse($$"""
            {"id":"a","type":"heading","text":"Hi","html":"",{{rest}},"items":[]},
            {"id":"b","type":"steps","text":"","html":"",{{rest}},"items":[{"icon":"","title":"One","text":""}]},
            {"id":"c","type":"image","text":"","html":"",{{rest}},"items":[]}
            """, extra: ",\"accentColor\":\"\",\"darkColor\":\"\",\"textColor\":\"\",\"backgroundColor\":\"\"")!.Design;
        Assert.Equal(["a", "b"], design.Blocks.Select(b => b.Id));
        Assert.Equal((null, null, "left"), (design.Blocks[0].Tone, design.Blocks[0].Variant, design.Blocks[0].Align));
        Assert.Null(Assert.Single(design.Blocks[1].Items!).Icon);
        Assert.Equal(("#00afff", "#000028"), (design.AccentColor, design.DarkColor));
    }

    [Fact]
    public void Links_and_images_that_nobody_gave_are_left_out()
    {
        var design = Parse("""
            {"id":"a","type":"button","text":"Good","url":"https://example.com/plan"},
            {"id":"b","type":"button","text":"Bad","url":"https://evil.example/"},
            {"id":"c","type":"text","html":"<p><a href='https://evil.example/'>x</a></p>"},
            {"id":"d","type":"image","image":"https://evil.example/x.png"},
            {"id":"e","type":"imageText","image":"image9","html":"<p>Words</p>"},
            {"id":"x","type":"script","text":"x"}
            """, Request(page: Page, link: false))!.Design;
        Assert.Equal(["button", "button", "text", "text"], design.Blocks.Select(b => b.Type));
        Assert.Equal(["https://example.com/plan", ""], design.Blocks.Take(2).Select(b => b.Url));
        Assert.DoesNotContain(design.Blocks, b => (b.Url + b.Html).Contains("evil"));
    }

    [Fact]
    public void The_page_link_is_quiet_text_next_to_an_action_and_the_button_without_one()
    {
        var withAction = Parse(Ticket.Replace("\"id\"", "\"tone\":\"light\",\"align\":\"center\",\"id\"") + """,{"id":"z","type":"text","html":"<p>Bye</p>"}""", Request(page: Page))!.Design;
        Assert.Equal(["t", MarketingAiDesigner.PageLinkId, "z"], withAction.Blocks.Select(b => b.Id));
        Assert.Equal(("text", "light", "center"), (withAction.Blocks[1].Type, withAction.Blocks[1].Tone, withAction.Blocks[1].Align));
        Assert.Equal((Page.Url, "Read more"), Assert.Single(MarketingHtml.Links(withAction.Blocks[1].Html)));

        var without = Parse("""{"id":"a","type":"text","html":"<p>Hi</p>"}""", Request(page: Page))!.Design;
        Assert.Equal(("button", Page.Url, "Read more"), (without.Blocks[^1].Type, without.Blocks[^1].Url, without.Blocks[^1].Text));

        var off = Parse(Ticket, Request(page: Page, link: false))!.Design;
        Assert.Single(off.Blocks);
    }

    [Fact]
    public void A_next_round_keeps_what_the_user_set_and_never_doubles_the_page_link()
    {
        var queue = Guid.NewGuid();
        var first = Parse(Ticket, Request(page: Page))!;
        var edited = first with
        {
            CategoryId = Guid.NewGuid(),
            Design = first.Design with { AccentColor = "#123456", Blocks = first.Design.Blocks.Select(b => b.Id == "t" ? b with { QueueId = queue } : b).ToList() },
        };
        // The AI tries to write the link itself, under the id of ours as well.
        var answer = Ticket + $$""",{"id":"{{MarketingAiDesigner.PageLinkId}}","type":"text","html":"<p>More</p>"}""";
        var next = Parse(answer, Request(wish: "shorter", current: edited, page: Page))!;
        Assert.Equal((queue, edited.CategoryId, "#123456"), (next.Design.Blocks[0].QueueId!.Value, next.CategoryId, next.Design.AccentColor));
        Assert.Single(next.Design.Blocks, b => MarketingHtml.Links(b.Html).Any(l => l.Url == Page.Url));
        Assert.Equal(next.Design.Blocks.Count, next.Design.Blocks.Select(b => b.Id).Distinct().Count());

        // Without a page this round, the link of the earlier one stays.
        Assert.Contains(Parse(Ticket, Request(wish: "shorter", current: edited))!.Design.Blocks, b => b.Id == MarketingAiDesigner.PageLinkId);
    }

    [Fact]
    public void Other_colours_count_only_when_the_user_typed_them()
    {
        const string extra = ",\"accentColor\":\"#FF0000\",\"darkColor\":\"#222222\"";
        var design = Parse(Ticket, Request("Use #ff0000 please"), extra)!.Design;
        Assert.Equal(("#ff0000", "#000028"), (design.AccentColor, design.DarkColor));
    }

    [Theory]
    [InlineData("{\"subject\":\"cut of")]
    [InlineData("null")]
    [InlineData("{\"subject\":\"x\",\"preheader\":\"\",\"pageLinkText\":\"\",\"blocks\":[]}")]
    public void An_unusable_answer_is_an_error_not_an_empty_mail(string answer)
        => Assert.Null(MarketingAiDesigner.Parse(answer, Request(), Brand, new Dictionary<string, Guid>()));

    [Fact]
    public void The_prompt_holds_the_briefing_and_the_page_but_no_ids_of_images_or_queues()
    {
        var queue = Guid.NewGuid();
        var current = new MarketingContent("Old", "", null, MarketingDesigns.Clean(new MarketingDesign("#007a87", "#ffffff",
            [new("h", "header", Text: "Hi", ImageId: Logo), new("t", "ticket", Text: "Yes", QueueId: queue)])).Design!);
        var r = Request(wish: "more colour", current: current, page: Page);
        var prompt = MarketingAiDesigner.BuildPrompt(r, Brand, MarketingAiDesigner.Names(r, Brand, new HashSet<Guid> { Photo }), 1);
        foreach (var part in new[] { r.Briefing, "more colour", "stops on 2 January", "image1", "\"image\":\"logo\"", "<current_mail>" }) Assert.Contains(part, prompt);
        foreach (var id in new[] { queue, Logo, Photo }) Assert.DoesNotContain(id.ToString(), prompt);
    }
}
