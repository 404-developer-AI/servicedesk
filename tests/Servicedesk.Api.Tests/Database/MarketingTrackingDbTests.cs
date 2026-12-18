using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using Servicedesk.Api.Tests.TestInfrastructure;
using Servicedesk.Infrastructure.Access;
using Servicedesk.Infrastructure.Auth;
using Servicedesk.Infrastructure.Mail.Ingest;
using Servicedesk.Infrastructure.Marketing;
using Servicedesk.Infrastructure.Persistence.Companies;
using Servicedesk.Infrastructure.Persistence.Taxonomy;
using Servicedesk.Infrastructure.Realtime;
using Servicedesk.Infrastructure.Security;
using Servicedesk.Infrastructure.Settings;
using Servicedesk.Infrastructure.Tickets;
using Servicedesk.Infrastructure.Triggers;
using Xunit;

namespace Servicedesk.Api.Tests.Database;

/// Opens, clicks, ticket buttons and the second mailing on real SQL.
[Collection(PostgresCollection.Name)]
public sealed class MarketingTrackingDbTests
{
    private readonly PostgresDatabase _db;
    private readonly InMemorySettingsService _settings = new();

    public MarketingTrackingDbTests(PostgresDatabase db) => _db = db;

    private MarketingMailingRepository Mailings => new(_db.DataSource);
    private MarketingTrackingRepository Tracking => new(_db.DataSource);

    private static string Unique(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..18];

    private async Task<T> ScalarAsync<T>(string sql, object? args = null)
    {
        await using var c = await _db.DataSource.OpenConnectionAsync();
        return (await c.ExecuteScalarAsync<T>(sql, args))!;
    }

    private sealed record Sent(Guid Mailing, Guid User, Guid Category, Guid Queue, MarketingTagRules Rules, List<string> Emails, List<string> Tokens);

    /// A finished mailing, sent ten minutes ago with one token per mail.
    private async Task<Sent> SentAsync(int addresses)
    {
        var seed = new DbSeed(_db.DataSource);
        var user = await seed.UserAsync();
        var queue = await seed.QueueAsync();
        var audience = new MarketingAudienceRepository(_db.DataSource);
        var category = (await audience.CreateCategoryAsync(Unique("cat"), "", "Marketing", default)).Id;
        var tag = (await audience.CreateTagAsync(Unique("tag"), default)).Id;
        var rules = new MarketingTagRules([tag], [], []);
        var subscribers = new MarketingSubscriberRepository(_db.DataSource);
        var emails = new List<string>();
        for (var i = 0; i < addresses; i++)
        {
            emails.Add($"{Unique("a")}@example.com");
            await subscribers.CreateAsync(new MarketingSubscriberInput(emails[i], "Ann", "Example", "", "Consent", "", [tag]), user, default);
        }
        var design = MarketingDesigns.Clean(new MarketingDesign("#007a87", "#f4f5f7",
        [
            new("b", "button", Text: "One", Url: "https://example.com/1"),
            new("t", "text", Html: "<p><a href=\"https://example.com/2\">Two</a> <a href=\"https://example.com/3\">Three</a></p>"),
            new("k", "ticket", Text: "Call me", QueueId: queue, Title: "Call back {{first_name}}", Note: "We call you."),
        ])).Design!;
        var (_, mailing) = await Mailings.CreateAsync(new MarketingMailingInput(Unique("news"), null, MarketingAudiences.Everyone, null), user, default);
        Assert.Equal((MarketingConfirmResult.Ok, addresses), await Mailings.ConfirmAsync(mailing, new MarketingContent("News", "", category, design),
            "Tagged", rules, new MarketingTracking(true, true), null, 0, 500, user, default));
        var tokens = new List<string>();
        foreach (var email in emails)
        {
            var (raw, hash) = LinkTokenCodec.MintOnce();
            tokens.Add(raw);
            await ScalarAsync<int?>("""
                UPDATE marketing_messages SET state = 'Sent', sent_utc = now() - interval '10 minutes', link_token_hash = @hash
                WHERE mailing_id = @mailing AND email = @email::citext
                """, new { hash, mailing, email });
        }
        await ScalarAsync<int?>("UPDATE marketing_mailings SET state = 'Completed' WHERE id = @mailing", new { mailing });
        return new Sent(mailing, user, category, queue, rules, emails, tokens);
    }

    private MarketingLinkService Service()
    {
        var taxonomy = new TaxonomyRepository(_db.DataSource);
        var audit = new FakeAuditLogger();
        var creator = new SystemTicketCreator(TriggerWriteKit.Tickets(_db.DataSource), taxonomy, new QueueStatusScope(taxonomy),
            Fake<IUserService>.Create((_, _) => Task.FromResult(false)), TriggerWriteKit.Sla(),
            Fake<ITriggerService>.Create((_, _) => Task.CompletedTask), new NullTicketListNotifier(), audit);
        return new MarketingLinkService(Tracking,
            new ContactLookupService(new CompanyRepository(_db.DataSource, new NoPhoneNormalizer()), _settings, audit, NullLogger<ContactLookupService>.Instance),
            creator, taxonomy, _settings, NullLogger<MarketingLinkService>.Instance);
    }

    private static string Key(string url) => new MarketingMailLinks("", "x", new MarketingTracking(true, true)).Url(url).Split('/')[^1];

    private async Task<MarketingMailing> StateAsync(Sent s) => (await Mailings.GetAsync(s.Mailing, default))!;

    [PostgresFact]
    public async Task Opens_and_clicks_count_once_per_person()
    {
        var s = await SentAsync(3);
        var links = Service();
        await links.RecordOpenAsync(s.Tokens[0], default);
        await links.RecordOpenAsync(s.Tokens[0], default);
        Assert.Equal("https://example.com/1", await links.FollowAsync(s.Tokens[1], Key("https://example.com/1"), default));
        await links.FollowAsync(s.Tokens[1], Key("https://example.com/1"), default);
        Assert.Null(await links.FollowAsync(s.Tokens[1], Key("https://evil.example/"), default));
        Assert.Null(await links.FollowAsync(LinkTokenCodec.MintOnce().Raw, Key("https://example.com/1"), default));

        var m = await StateAsync(s);
        Assert.Equal((2, 1), (m.Opened, m.Clicked)); // a click is an open too
        Assert.Equal([new MarketingLinkClicks("https://example.com/1", 1, 2)], await Tracking.ListClicksAsync(s.Mailing, default));
        var (clicked, _) = await Mailings.ListRecipientsAsync(s.Mailing, "clicked", null, 1, 50, default);
        Assert.Equal(s.Emails[1], Assert.Single(clicked).Email);
    }

    [PostgresFact]
    public async Task A_mail_scanner_still_reaches_the_page_but_does_not_count()
    {
        var s = await SentAsync(2);
        var links = Service();
        // All links at once, long after sending.
        for (var i = 1; i <= 3; i++) Assert.NotNull(await links.FollowAsync(s.Tokens[0], Key($"https://example.com/{i}"), default));
        // Right after sending.
        await ScalarAsync<int?>("UPDATE marketing_messages SET sent_utc = now() WHERE mailing_id = @Mailing", new { s.Mailing });
        await links.FollowAsync(s.Tokens[1], Key("https://example.com/1"), default);
        await links.RecordOpenAsync(s.Tokens[1], default);

        var m = await StateAsync(s);
        Assert.Equal((0, 0), (m.Opened, m.Clicked));
        Assert.Empty(await Tracking.ListClicksAsync(s.Mailing, default));
    }

    [PostgresFact]
    public async Task A_ticket_button_makes_one_ticket_only_after_confirming()
    {
        await new DbSeed(_db.DataSource).TaxonomyAsync();
        var s = await SentAsync(1);
        var links = Service();
        var contacts = "SELECT count(*)::int FROM contacts WHERE email = @email::citext";
        Assert.StartsWith("/mail-ticket/", await links.FollowAsync(s.Tokens[0], new MarketingMailLinks("", "x", new(true, true)).Ticket("k").Split('/')[^1], default));
        var page = await links.GetTicketPageAsync(s.Tokens[0], "k", default);
        Assert.Equal(("Call me", "We call you.", (long?)null), (page!.Title, page.Note, page.TicketNumber));
        Assert.DoesNotContain(s.Emails[0], page.Email);
        Assert.Equal(0, await ScalarAsync<int>(contacts, new { email = s.Emails[0] }));
        Assert.Null(await links.GetTicketPageAsync(s.Tokens[0], "b", default)); // not a ticket button

        var companies = await ScalarAsync<int>("SELECT count(*)::int FROM companies");
        var both = await Task.WhenAll(
            links.RequestTicketAsync(s.Tokens[0], "k", "Please <b>call</b>\nafter noon", default),
            links.RequestTicketAsync(s.Tokens[0], "k", "", default));
        Assert.Contains(both, r => r.Result == MarketingTicketResult.Ok);
        var again = await links.RequestTicketAsync(s.Tokens[0], "k", "", default);
        Assert.Equal(MarketingTicketResult.Ok, again.Result);
        Assert.NotNull(again.Page!.TicketNumber);

        Assert.Equal(1, await ScalarAsync<int>("SELECT count(*)::int FROM tickets WHERE queue_id = @Queue", new { s.Queue }));
        Assert.Equal(("Call back Ann", "marketing"), await RowAsync(s.Queue));
        Assert.Equal(1, await ScalarAsync<int>(contacts, new { email = s.Emails[0] }));
        Assert.Equal(companies, await ScalarAsync<int>("SELECT count(*)::int FROM companies"));
        Assert.DoesNotContain("<b>call</b>", await ScalarAsync<string>(
            "SELECT COALESCE(b.body_html, '') FROM ticket_bodies b JOIN tickets t ON t.id = b.ticket_id WHERE t.queue_id = @Queue", new { s.Queue }));
        Assert.Equal(1, (await StateAsync(s)).Requested);
    }

    private async Task<(string Subject, string Type)> RowAsync(Guid queue)
    {
        await using var c = await _db.DataSource.OpenConnectionAsync();
        return await c.QuerySingleAsync<(string, string)>(
            "SELECT t.subject, y.code::text FROM tickets t JOIN ticket_types y ON y.id = t.ticket_type_id WHERE t.queue_id = @queue", new { queue });
    }

    [PostgresFact]
    public async Task A_button_whose_queue_is_gone_makes_nothing_and_can_be_tried_again()
    {
        await new DbSeed(_db.DataSource).TaxonomyAsync();
        var s = await SentAsync(1);
        await ScalarAsync<int?>("UPDATE queues SET is_active = FALSE WHERE id = @Queue", new { s.Queue });
        Assert.Equal(MarketingTicketResult.Unavailable, (await Service().RequestTicketAsync(s.Tokens[0], "k", "", default)).Result);
        Assert.Equal(0, await ScalarAsync<int>("SELECT count(*)::int FROM contacts WHERE email = @email::citext", new { email = s.Emails[0] }));
        await ScalarAsync<int?>("UPDATE queues SET is_active = TRUE WHERE id = @Queue", new { s.Queue });
        Assert.Equal(MarketingTicketResult.Ok, (await Service().RequestTicketAsync(s.Tokens[0], "k", "", default)).Result);
    }

    [PostgresFact]
    public async Task The_second_mailing_goes_once_to_who_did_not_react()
    {
        var s = await SentAsync(5);
        await Service().FollowAsync(s.Tokens[0], Key("https://example.com/1"), default);
        await Service().RecordOpenAsync(s.Tokens[1], default); // an open alone is no reaction
        await ScalarAsync<int?>("UPDATE marketing_messages SET replied_utc = now() WHERE mailing_id = @Mailing AND email = @email::citext", new { s.Mailing, email = s.Emails[2] });
        await new MarketingOptOutRepository(_db.DataSource, new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider())
            .AddOptOutAsync(s.Emails[3], s.Category, "Recipient", null, default);
        Assert.Equal(1, (await StateAsync(s)).Unsubscribed);

        var (result, draft) = await Mailings.CreateResendAsync(s.Mailing, s.User, default);
        Assert.Equal(MarketingWriteResult.Ok, result);
        Assert.Equal(MarketingWriteResult.InUse, (await Mailings.CreateResendAsync(s.Mailing, s.User, default)).Result);
        Assert.Equal(draft, (await StateAsync(s)).ResentById);
        Assert.Equal((MarketingAudiences.Resend, s.Mailing), ((await Mailings.GetAsync(draft, default))!.Audience, (await Mailings.GetAsync(draft, default))!.ResendOfId));

        var rules = MarketingTagRules.Everyone with { ResendOf = s.Mailing };
        Assert.Equal(2, (await Mailings.CountAudienceAsync(rules, s.Category, default)).Reachable);
        Assert.Equal((MarketingConfirmResult.Ok, 2), await Mailings.ConfirmAsync(draft, new MarketingContent("Again", "", s.Category,
            MarketingDesigns.Clean(new MarketingDesign("#007a87", "#f4f5f7", [new("t", "text", Html: "<p>Hi</p>")])).Design!),
            "x", rules, new MarketingTracking(false, false), null, 0, 500, s.User, default));
        var (items, _) = await Mailings.ListRecipientsAsync(draft, "all", null, 1, 50, default);
        Assert.Equal(new[] { s.Emails[1], s.Emails[4] }.Order(), items.Select(i => i.Email).Order());
        await Mailings.CancelAsync(draft, default);
    }

    [PostgresFact]
    public async Task The_list_numbers_leave_out_who_cannot_be_mailed()
    {
        var before = await Tracking.GetListNumbersAsync(default);
        var s = await SentAsync(2);
        await new MarketingOptOutRepository(_db.DataSource, new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider())
            .AddOptOutAsync(s.Emails[0], null, "Recipient", null, default);
        var after = await Tracking.GetListNumbersAsync(default);
        Assert.Equal((2, 1, 2, 1), (after.Total - before.Total, after.Reachable - before.Reachable, after.Added - before.Added, after.Unsubscribed - before.Unsubscribed));
    }
}
