using Servicedesk.Infrastructure.Marketing;
using Xunit;

namespace Servicedesk.Api.Tests;

/// The designed blocks (header, callout, facts, steps, columns), their
/// backgrounds and icons.
public sealed class MarketingBlockTests
{
    private static readonly MarketingFooter Footer = new("Example BV", "Unsubscribe", "https://desk.example.com/x", "");
    private static readonly MarketingRecipient Ann = new("ann@example.com", "Ann <b>", "", "");

    private static MarketingDesign Design(params MarketingBlock[] blocks)
        => MarketingDesigns.Clean(new MarketingDesign("#00afff", "#ffffff", blocks, "#000028", "#0f0f0f")).Design!;

    private static string Html(params MarketingBlock[] blocks)
        => MarketingRenderer.Html(new("S", "", null, Design(blocks)), Ann, Footer, id => $"cid:{id:N}");

    [Fact]
    public void Every_icon_is_in_the_build_in_both_colours()
    {
        foreach (var name in MarketingIcons.Names)
            foreach (var background in new[] { "#000000", "#ffffff" })
                Assert.Equal(0x89, MarketingIcons.Read(MarketingIcons.Id(name, background))![0]);
        Assert.Null(MarketingIcons.Read(Guid.NewGuid()));
    }

    [Theory]
    [InlineData("#00afff", "#000028")]
    [InlineData("#ffff00", "#ffffff")]
    [InlineData("#808080", "#808080")]
    [InlineData("#000000", "#000000")]
    public void Text_and_links_stay_readable_on_every_background(string accent, string dark)
    {
        var d = new MarketingDesign(accent, "#ffffff", [], dark, "#eeeeee");
        foreach (var tone in new[] { null, MarketingTones.Light, MarketingTones.Dark, MarketingTones.Accent })
        {
            var p = MarketingColors.Of(d, tone);
            // Mid-grey allows no more than 3.9 with either text colour.
            Assert.True(MarketingColors.Contrast(p.Text, p.Background) >= 3.7, $"text on {tone}");
            Assert.True(MarketingColors.Contrast(p.Link, p.Background) >= 3.7, $"link on {tone}");
        }
    }

    [Fact]
    public void A_design_from_before_the_new_colours_still_works()
    {
        var old = new MarketingDesign("#007a87", "#f4f5f7", [new("t", "text", Html: "<p><a href=\"https://example.com\">x</a></p>")]);
        var html = MarketingRenderer.Html(new("S", "", null, old), Ann, Footer, _ => null);
        Assert.Contains("color:#1f2933", html);
        Assert.Contains("color:#007a87;text-decoration:underline", html);
    }

    [Fact]
    public void Values_in_items_and_titles_are_text_never_markup()
    {
        var html = Html(new("h", "header", Text: "Hi {{first_name}}", Note: "<i>"), new("c", "callout", Text: "{{first_name}}", Html: "<p>x</p>"),
            new("f", "facts", Items: [new("calendar", "{{first_name}}", "<script>")]), new("s", "steps", Items: [new(null, "<u>", "{{first_name}}")]));
        foreach (var bad in new[] { "Ann <b>", "<script>", "<i>", "<u>" }) Assert.DoesNotContain(bad, html);
        Assert.Contains($"cid:{MarketingIcons.Id("calendar", "#00afff"):N}", html);
    }

    [Fact]
    public void Items_are_limited_and_unknown_icons_and_backgrounds_are_dropped()
    {
        var b = Design(new MarketingBlock("f", "facts", Tone: "red;x", Variant: "x", Items: [new("../evil", "A", "B")])).Blocks[0];
        Assert.Equal((null, null, null), (b.Tone, b.Variant, b.Items![0].Icon));
        var many = Enumerable.Repeat(new MarketingItem(null, "A"), 5).ToList();
        Assert.NotNull(MarketingDesigns.Clean(new MarketingDesign("#00afff", "#ffffff", [new("f", "facts", Items: many)])).Error);
        Assert.Null(Design(new MarketingBlock("t", "divider", Items: many)).Blocks[0].Items);
        Assert.NotNull(MarketingDesigns.Clean(new MarketingDesign("#00afff", "#ffffff", [new("f", "facts", Items: [new(null, new string('x', 301))])])).Error);
        Assert.NotNull(MarketingDesigns.Clean(new MarketingDesign("#00afff", "#ffffff", [], "red")).Error);
    }

    [Fact]
    public void The_logo_stands_on_white_unless_it_is_made_for_the_colour()
    {
        var logo = Guid.NewGuid();
        Assert.Contains("background:#ffffff;padding:20px 32px;\"><img", Html(new MarketingBlock("h", "header", Text: "T", ImageId: logo)));
        Assert.DoesNotContain("padding:20px 32px;\"><img", Html(new MarketingBlock("h", "header", Text: "T", ImageId: logo, Variant: "inside")));
    }

    [Fact]
    public void The_plain_text_part_has_everything_the_blocks_say()
    {
        var c = new MarketingContent("S", "", null, Design(new("h", "header", Text: "Title", Note: "Below"), new("c", "callout", Text: "Note", Html: "<p>Act now</p>"),
            new("f", "facts", Items: [new(null, "2 January", "Last day")]), new("s", "steps", Items: [new(null, "One", "Do it"), new(null, "Two")])));
        var text = MarketingRenderer.Text(c, Ann, Footer).Replace("\r\n", "\n");
        Assert.Contains("Title\nBelow\n\nNote\nAct now\n\n- 2 January: Last day\n\n1. One: Do it\n2. Two", text);
    }
}
