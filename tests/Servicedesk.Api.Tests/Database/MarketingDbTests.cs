using System.Text;
using Dapper;
using Microsoft.AspNetCore.DataProtection;
using Servicedesk.Domain.Search;
using Servicedesk.Infrastructure.Marketing;
using Servicedesk.Infrastructure.Search;
using Xunit;

namespace Servicedesk.Api.Tests.Database;

/// Marketing on real SQL: who may be mailed, opt-outs that outlive a delete
/// and a re-import, tag rules, the import and the search boundary.
[Collection(PostgresCollection.Name)]
public sealed class MarketingDbTests
{
    private readonly PostgresDatabase _db;

    public MarketingDbTests(PostgresDatabase db) => _db = db;

    private static readonly IDataProtectionProvider Protection = new EphemeralDataProtectionProvider();

    private MarketingSubscriberRepository Addresses => new(_db.DataSource);
    private MarketingAudienceRepository Audience => new(_db.DataSource);
    private MarketingOptOutRepository OptOuts => new(_db.DataSource, Protection);

    private static string Unique(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..16];
    private static string NewEmail() => $"{Unique("m")}@example.com";

    private Task<Guid> UserAsync() => new DbSeed(_db.DataSource).UserAsync();

    private static MarketingSubscriberInput Input(string email, params Guid[] tags)
        => new(email, "Ann", "Example", "Example BV", "Consent", "", tags);

    private async Task<Guid> TagAsync() => (await Audience.CreateTagAsync(Unique("tag"), default)).Id;

    private async Task<Guid> CategoryAsync(string kind) => (await Audience.CreateCategoryAsync(Unique("cat"), "", kind, default)).Id;

    private async Task<int> ReachableAsync(Guid tag, Guid category)
        => (await Audience.GetReachAsync(new MarketingTagRules([], [tag], []), default)).Categories.Single(c => c.CategoryId == category).Reachable;

    [PostgresFact]
    public async Task Opt_outs_count_per_category_and_never_stop_a_service_mail()
    {
        var user = await UserAsync();
        var (tag, news, promo, service) = (await TagAsync(), await CategoryAsync("Marketing"), await CategoryAsync("Marketing"), await CategoryAsync("Service"));
        var email = NewEmail();
        await Addresses.CreateAsync(Input(email, tag), user, default);

        Assert.True(await OptOuts.AddOptOutAsync(email, news, "Agent", user, default));
        Assert.Equal((0, 1, 1), (await ReachableAsync(tag, news), await ReachableAsync(tag, promo), await ReachableAsync(tag, service)));

        Assert.True(await OptOuts.AddOptOutAsync(email, null, "Agent", user, default));
        Assert.Equal((0, 0, 1), (await ReachableAsync(tag, news), await ReachableAsync(tag, promo), await ReachableAsync(tag, service)));

        // A category added later is covered by "all marketing" too.
        Assert.Equal(0, await ReachableAsync(tag, await CategoryAsync("Marketing")));
        // Nobody can be opted out of a service category.
        Assert.False(await OptOuts.AddOptOutAsync(email, service, "Agent", user, default));

        // A block stops everything.
        Assert.True(await OptOuts.BlockAsync(email, "bounced twice", user, default));
        Assert.Equal(0, await ReachableAsync(tag, service));
        Assert.Equal(1, (await Audience.GetReachAsync(new MarketingTagRules([tag], [], []), default)).Blocked);
    }

    [PostgresFact]
    public async Task The_recipient_changes_only_marketing_categories_through_the_link()
    {
        var (news, promo, service) = (await CategoryAsync("Marketing"), await CategoryAsync("Marketing"), await CategoryAsync("Service"));
        var email = NewEmail();
        var token = await OptOuts.GetOrCreateTokenAsync(email, default);
        Assert.Equal(token, await OptOuts.GetOrCreateTokenAsync(email, default));

        Assert.True(await OptOuts.SaveByTokenAsync(token, false, [news, service, Guid.NewGuid()], default));
        var prefs = await OptOuts.GetByTokenAsync(token, default);
        Assert.Equal(email, prefs!.Email);
        Assert.False(prefs.OptedOutOfAll);
        Assert.Equal([news], prefs.OptedOutCategoryIds);

        // An opt-out of a category that is now inactive is not on the page and stays.
        await Audience.UpdateCategoryAsync(news, Unique("cat"), "", false, default);
        Assert.True(await OptOuts.SaveByTokenAsync(token, true, [promo], default));
        prefs = await OptOuts.GetByTokenAsync(token, default);
        Assert.True(prefs!.OptedOutOfAll);
        Assert.Equal(new[] { news, promo }.OrderBy(x => x), prefs.OptedOutCategoryIds.OrderBy(x => x));

        // Saving the same choice changes nothing; subscribing again does.
        Assert.False(await OptOuts.SaveByTokenAsync(token, true, [promo], default));
        Assert.True(await OptOuts.SaveByTokenAsync(token, false, [], default));
        prefs = await OptOuts.GetByTokenAsync(token, default);
        Assert.False(prefs!.OptedOutOfAll);
        Assert.Equal([news], prefs.OptedOutCategoryIds);

        var other = new LinkTokenProbe().Random();
        Assert.Null(await OptOuts.GetByTokenAsync(other, default));
        Assert.Null(await OptOuts.SaveByTokenAsync(other, true, [], default));
    }

    private sealed class LinkTokenProbe
    {
        public string Random() => new Servicedesk.Infrastructure.Security.LinkTokenCodec(Protection, "test").Mint().Raw;
    }

    [PostgresFact]
    public async Task An_opt_out_and_its_link_survive_delete_and_reimport()
    {
        var user = await UserAsync();
        var (tag, news) = (await TagAsync(), await CategoryAsync("Marketing"));
        var email = NewEmail();
        var id = await Addresses.CreateAsync(Input(email, tag), user, default);
        var token = await OptOuts.GetOrCreateTokenAsync(email, default);
        await OptOuts.SaveByTokenAsync(token, true, [], default);

        Assert.True(await Addresses.DeleteAsync(id!.Value, default));
        Assert.True((await OptOuts.GetByTokenAsync(token, default))!.OptedOutOfAll);

        var report = await ImportAsync(user, $"Email\n{email.ToUpperInvariant()}", tags: [tag]);
        Assert.Equal((1, 1), (report.Added, report.AlreadyOptedOut));
        Assert.Equal(0, await ReachableAsync(tag, news));
        var row = Assert.Single((await Addresses.ListAsync(new(email, MarketingTagRules.Everyone, "optedout", 1, 10), default)).Items);
        Assert.True(row.OptedOutOfAll);
    }

    [PostgresFact]
    public async Task Segment_rules_combine_any_all_and_none()
    {
        var user = await UserAsync();
        var (a, b, c) = (await TagAsync(), await TagAsync(), await TagAsync());
        await Addresses.CreateAsync(Input(NewEmail(), a), user, default);
        await Addresses.CreateAsync(Input(NewEmail(), a, b), user, default);
        await Addresses.CreateAsync(Input(NewEmail(), a, b, c), user, default);

        async Task<int> Count(MarketingTagRules r) => (await Audience.GetReachAsync(r, default)).Total;
        Assert.Equal(3, await Count(new([a, b], [], [])));
        Assert.Equal(2, await Count(new([], [a, b], [])));
        Assert.Equal(1, await Count(new([a], [b], [c])));

        var (result, id) = await Audience.SaveSegmentAsync(null, Unique("seg"), "", new([a], [b], [c]), default);
        Assert.Equal(MarketingWriteResult.Ok, result);
        Assert.Equal(1, (await Audience.ListSegmentsAsync(default)).Single(s => s.Id == id).AddressCount);
        var rules = await Audience.GetSegmentRulesAsync(id, default);
        Assert.Equal(1, (await Addresses.ListAsync(new(null, rules!, "all", 1, 10), default)).Total);

        // Dropping the exclude tag would silently widen the audience.
        Assert.Equal(MarketingWriteResult.InUse, await Audience.DeleteTagAsync(c, default));
        // A vanished tag is refused and the stored rules stay as they were.
        Assert.Equal(MarketingWriteResult.NotFound,
            (await Audience.SaveSegmentAsync(id, Unique("seg"), "", new([a], [], [Guid.NewGuid()]), default)).Result);
        Assert.Equal([c], (await Audience.GetSegmentRulesAsync(id, default))!.None);
    }

    private Task<MarketingImportReport> ImportAsync(Guid user, string csv, Guid[]? tags = null, bool overwrite = false, bool dryRun = false,
        string target = MarketingImportTargets.Addresses, string basis = "Customer")
    {
        var file = MarketingCsv.Parse(Encoding.UTF8.GetBytes(csv), 100);
        return new MarketingImportService(_db.DataSource).RunAsync(file,
            new MarketingImportOptions(target, MarketingImportMapping.Guess(file.Headers), basis, "", tags ?? [], overwrite), user, dryRun, default);
    }

    [PostgresFact]
    public async Task Import_previews_without_writing_and_keeps_consent_and_filled_fields()
    {
        var user = await UserAsync();
        var (known, fresh, tagName) = (NewEmail(), NewEmail(), Unique("tag"));
        await Addresses.CreateAsync(Input(known), user, default);
        var csv = $"Email;First name;Company;Tags\n{known};Other;New BV;{tagName}\n{fresh};Bo;;{tagName}\nnope;;;";

        var preview = await ImportAsync(user, csv, dryRun: true);
        Assert.Equal((1, 1, 1, 1), (preview.Added, preview.Existing, preview.Invalid, preview.NewTags));
        Assert.Equal(0, (await Addresses.ListAsync(new(fresh, MarketingTagRules.Everyone, "all", 1, 10), default)).Total);
        Assert.DoesNotContain(await Audience.ListTagsAsync(default), t => t.Name == tagName);

        var report = await ImportAsync(user, csv);
        Assert.Equal((preview.Added, preview.Existing, preview.NewTags), (report.Added, report.Existing, report.NewTags));
        var row = Assert.Single((await Addresses.ListAsync(new(known, MarketingTagRules.Everyone, "all", 1, 10), default)).Items);
        Assert.Equal(("Ann", "Example BV", "Consent", "Manual"), (row.FirstName, row.CompanyName, row.ConsentBasis, row.Source));
        Assert.Single(row.TagIds);

        await ImportAsync(user, csv, overwrite: true);
        row = Assert.Single((await Addresses.ListAsync(new(known, MarketingTagRules.Everyone, "all", 1, 10), default)).Items);
        Assert.Equal(("Other", "New BV", "Consent"), (row.FirstName, row.CompanyName, row.ConsentBasis));
    }

    [PostgresFact]
    public async Task Importing_unsubscribes_adds_opt_outs_but_no_addresses()
    {
        var user = await UserAsync();
        var email = NewEmail();
        var report = await ImportAsync(user, $"Email\n{email}", target: MarketingImportTargets.OptOuts, basis: "");
        Assert.Equal(1, report.Added);
        var row = Assert.Single((await OptOuts.ListAsync(email, 1, 10, default)).Items);
        Assert.True(row.OptedOutOfAll);
        Assert.False(row.OnList);
        Assert.Equal(1, await OptOuts.ClearOptOutsAsync(email, default));
        Assert.Equal(0, (await OptOuts.ListAsync(email, 1, 10, default)).Total);
    }

    [PostgresFact]
    public async Task Nothing_here_creates_a_contact()
    {
        var user = await UserAsync();
        var email = NewEmail();
        await ImportAsync(user, $"Email\n{email}");
        await OptOuts.GetOrCreateTokenAsync(email, default);
        await using var c = await _db.DataSource.OpenConnectionAsync();
        Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT count(*)::int FROM contacts WHERE email = @email::citext", new { email }));
    }

    // ---- search -------------------------------------------------------------

    private static readonly IReadOnlySet<string> Flag = new HashSet<string> { SearchFeature.Marketing };

    [PostgresFact]
    public async Task Search_finds_an_address_only_with_the_flag()
    {
        var email = NewEmail();
        var id = await Addresses.CreateAsync(Input(email), await UserAsync(), default);
        var source = new MarketingSubscriberSearchSource(_db.DataSource);
        var query = new SearchRequest(email, null, 20, 0);

        var hits = await source.SearchAsync(query, new SearchPrincipal(Guid.NewGuid(), "Agent", Array.Empty<Guid>(), Flag), default);
        Assert.Equal(id.ToString(), hits.Hits[0].EntityId);

        foreach (var denied in new[]
        {
            new SearchPrincipal(Guid.NewGuid(), "Agent", Array.Empty<Guid>()),
            new SearchPrincipal(Guid.NewGuid(), "Admin", null),
            new SearchPrincipal(Guid.NewGuid(), "Customer", Array.Empty<Guid>(), Flag),
        })
        {
            Assert.False(source.IsAvailableFor(denied));
            Assert.Empty((await source.SearchAsync(query, denied, default)).Hits);
        }
    }
}
