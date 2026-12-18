using Dapper;
using Servicedesk.Api.Tests.TestInfrastructure;
using Servicedesk.Infrastructure.Marketing;
using Servicedesk.Infrastructure.Security;
using Xunit;

namespace Servicedesk.Api.Tests.Database;

/// A/B tests of mailings on real SQL: who gets which version, that the rest
/// waits, and which version the rest gets.
[Collection(PostgresCollection.Name)]
public sealed class MarketingAbTestDbTests : IAsyncLifetime
{
    private readonly PostgresDatabase _db;

    public MarketingAbTestDbTests(PostgresDatabase db) => _db = db;

    public async Task InitializeAsync()
    {
        if (_db.DataSource is null) return; // skipped without a test database
        await ExecAsync("UPDATE marketing_mailings SET state = 'Cancelled' WHERE state IN ('Active','Paused')");
        await ExecAsync("UPDATE marketing_messages SET state = 'Cancelled' WHERE state IN ('Queued','Sending')");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private MarketingMailingRepository Mailings => new(_db.DataSource);
    private MarketingOutboxRepository Outbox => new(_db.DataSource);
    private MarketingTestRepository Tests => new(_db.DataSource);

    private static string Unique(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..18];

    private async Task ExecAsync(string sql, object? args = null)
    {
        await using var c = await _db.DataSource.OpenConnectionAsync();
        await c.ExecuteAsync(sql, args);
    }

    private async Task<T> ScalarAsync<T>(string sql, object? args = null)
    {
        await using var c = await _db.DataSource.OpenConnectionAsync();
        return (await c.ExecuteScalarAsync<T>(sql, args))!;
    }

    private static MarketingDesign Design(string text)
        => MarketingDesigns.Clean(new MarketingDesign("#007a87", "#f4f5f7", [new("b", "button", Text: text, Url: $"https://example.com/{text}")])).Design!;

    /// A started mailing with version B; returns its id and the user.
    private async Task<(Guid Id, Guid User)> StartedAsync(int addresses, int percent, int waitHours = 4, string winnerBy = "Clicks")
    {
        var user = await new DbSeed(_db.DataSource).UserAsync();
        await ExecAsync("UPDATE users SET marketing_enabled = TRUE WHERE id = @user", new { user });
        var audience = new MarketingAudienceRepository(_db.DataSource);
        var category = (await audience.CreateCategoryAsync(Unique("cat"), "", "Marketing", default)).Id;
        var tag = (await audience.CreateTagAsync(Unique("tag"), default)).Id;
        var subscribers = new MarketingSubscriberRepository(_db.DataSource);
        for (var i = 0; i < addresses; i++)
            await subscribers.CreateAsync(new MarketingSubscriberInput($"{Unique("a")}@example.com", "Ann", "Example", "", "Consent", "", [tag]), user, default);
        var input = new MarketingMailingInput(Unique("news"), null, MarketingAudiences.Everyone, null, true, true);
        var (_, id) = await Mailings.CreateAsync(input, user, default);
        await Mailings.UpdateAsync(id, input with { Test = new MarketingTestInput("Subject", "B!", null, percent, waitHours, winnerBy) }, default);
        Assert.Equal((MarketingConfirmResult.Ok, addresses), await Mailings.ConfirmAsync(id, new MarketingContent("A!", "", category, Design("a")), "Tagged",
            new MarketingTagRules([tag], [], []), new MarketingTracking(true, true), null, 0, 500, user, default,
            new MarketingFrozenTest(new MarketingContent("B!", "", category, Design("b")), percent)));
        return (id, user);
    }

    /// Sends everything the outbox gives; returns the subjects.
    private async Task<List<string>> SendAllAsync()
    {
        var subjects = new List<string>();
        while (await Outbox.ClaimNextAsync(default) is { } m)
        {
            Assert.Contains(m.Subject == "A!" ? "example.com/a" : "example.com/b", m.Design);
            subjects.Add(m.Subject);
            await Outbox.SaveDraftAsync(m.Id, "g", $"<{m.Id:N}@mail>", null, default);
            await Outbox.MarkSentAsync(m.Id, default);
        }
        return subjects;
    }

    private Task AgeAsync(Guid id, int hours) => ExecAsync(
        "UPDATE marketing_messages SET sent_utc = sent_utc - make_interval(hours => @hours) WHERE mailing_id = @id", new { id, hours });

    /// The first <paramref name="count"/> test mails of a version get a reaction.
    private Task ReactAsync(Guid id, string variant, int count, string column) => ExecAsync($"""
        UPDATE marketing_messages SET {column} = now() WHERE id IN (
            SELECT id FROM marketing_messages WHERE mailing_id = @id AND variant = @variant AND in_test ORDER BY id LIMIT @count)
        """, new { id, variant, count });

    private async Task<(Guid, string)[]> DecideAsync() => (await Tests.DecideDueAsync(default)).Select(d => (d.Id, d.Winner)).ToArray();

    [PostgresFact]
    public async Task The_rest_waits_and_gets_the_version_with_the_most_clicks()
    {
        var (id, _) = await StartedAsync(20, 40);
        var first = await SendAllAsync();
        Assert.Equal(4, first.Count(s => s == "A!"));
        Assert.Equal(4, first.Count(s => s == "B!"));

        var state = await Tests.GetStateAsync(id, default);
        Assert.Equal((12, 0), (state.Held, state.TestOpen));
        Assert.NotNull(state.DecideUtc);
        Assert.Equal([("A", "A!", 4), ("B", "B!", 4)], state.Versions.Select(v => (v.Version, v.Subject, v.Delivered)));

        // Opens don't count when clicks decide.
        await ReactAsync(id, "A", 4, "opened_utc");
        await ReactAsync(id, "B", 1, "clicked_utc");
        Assert.Empty(await DecideAsync());
        Assert.Empty(await Mailings.CompleteSettledAsync(default));

        await AgeAsync(id, 5);
        Assert.Equal([(id, "B")], await DecideAsync());
        Assert.Empty(await DecideAsync());
        Assert.Equal(Enumerable.Repeat("B!", 12), await SendAllAsync());
        Assert.Equal(id, Assert.Single(await Mailings.CompleteSettledAsync(default)).Id);
        var mailing = (await Mailings.GetAsync(id, default))!;
        Assert.Equal(("B", 20), (mailing.TestWinner, mailing.Sent));
        // The result stays that of the test alone.
        Assert.Equal([4, 4], (await Tests.GetStateAsync(id, default)).Versions.Select(v => v.Recipients));
    }

    [PostgresFact]
    public async Task Shares_count_not_numbers_and_a_draw_goes_to_version_a()
    {
        // Two clicks of four against one of one.
        var (id, _) = await StartedAsync(20, 40, winnerBy: "Opens");
        await SendAllAsync();
        await ReactAsync(id, "A", 2, "opened_utc");
        await ReactAsync(id, "B", 1, "opened_utc");
        await ExecAsync("UPDATE marketing_messages SET bounced_utc = now() WHERE mailing_id = @id AND variant = 'B' AND opened_utc IS NULL", new { id });
        await AgeAsync(id, 5);
        Assert.Equal([(id, "B")], await DecideAsync());

        var (draw, _) = await StartedAsync(10, 20);
        // Not while a test mail is still waiting.
        await ExecAsync("UPDATE marketing_mailings SET state = 'Cancelled' WHERE id = @id", new { id });
        await AgeAsync(draw, 5);
        Assert.Empty(await DecideAsync());
        await SendAllAsync();
        await AgeAsync(draw, 5);
        Assert.Equal([(draw, "A")], await DecideAsync());
    }

    [PostgresFact]
    public async Task A_person_can_choose_early_and_only_once()
    {
        var (id, _) = await StartedAsync(20, 40);
        Assert.True(await Tests.ChooseAsync(id, "B", default));
        Assert.False(await Tests.ChooseAsync(id, "A", default));
        Assert.Equal(Enumerable.Repeat("B!", 20), await SendAllAsync());
    }

    [PostgresFact]
    public async Task Testing_with_everyone_holds_nobody_back_and_has_no_winner()
    {
        var (id, _) = await StartedAsync(11, 100);
        var sent = await SendAllAsync();
        Assert.Equal((6, 5), (sent.Count(s => s == "A!"), sent.Count(s => s == "B!")));
        await AgeAsync(id, 5);
        Assert.Empty(await DecideAsync());
        Assert.False(await Tests.ChooseAsync(id, "A", default));
        Assert.Single(await Mailings.CompleteSettledAsync(default));
    }

    [PostgresFact]
    public async Task Links_of_a_mail_come_from_its_own_version()
    {
        var (id, _) = await StartedAsync(2, 100);
        await SendAllAsync();
        var tracking = new MarketingTrackingRepository(_db.DataSource);
        foreach (var version in new[] { "A", "B" })
        {
            var (_, hash) = LinkTokenCodec.MintOnce();
            await ExecAsync("UPDATE marketing_messages SET link_token_hash = @hash WHERE mailing_id = @id AND variant = @version", new { hash, id, version });
            var found = (await tracking.FindAsync(hash, default))!;
            Assert.Equal(version + "!", found.Subject);
            Assert.Contains("example.com/" + version.ToLowerInvariant(), found.Design);
        }
        Assert.Equal("B!", (await Mailings.GetContentAsync(id, true, default))!.Subject);
    }

    [PostgresFact]
    public async Task Stopping_a_mailing_also_stops_who_was_held_back()
    {
        var (id, _) = await StartedAsync(20, 40);
        Assert.True(await Mailings.CancelAsync(id, default));
        Assert.Equal(0, await ScalarAsync<int>("SELECT count(*)::int FROM marketing_messages WHERE mailing_id = @id AND state <> 'Cancelled'", new { id }));
        Assert.Empty(await SendAllAsync());
    }

    [Theory]
    [InlineData(20, 40, 8)]
    [InlineData(21, 20, 4)]
    [InlineData(5, 10, 2)]
    [InlineData(1, 50, 1)]
    [InlineData(11, 100, 11)]
    public void The_test_group_is_even(int recipients, int percent, int expected)
        => Assert.Equal(expected, MarketingMailingRepository.TestSize(recipients, percent));
}
