using Servicedesk.Infrastructure.Integrations.M365;
using Xunit;

namespace Servicedesk.Api.Tests.Database;

/// The report "Exclude" choice on real SQL: it survives a sync (which
/// replaces the mailbox rows wholesale) until it is unticked, and only a
/// synced mailbox of that company can be excluded.
[Collection(PostgresCollection.Name)]
public sealed class M365MailboxExclusionDbTests
{
    private readonly PostgresDatabase _db;

    public M365MailboxExclusionDbTests(PostgresDatabase db) => _db = db;

    private static M365MailboxRow Row(string objectId, string name) =>
        new() { ObjectId = objectId, DisplayName = name, Mail = $"{name.ToLowerInvariant()}@example.test" };

    [PostgresFact]
    public async Task Exclusion_survives_a_sync_until_it_is_unticked()
    {
        var seed = new DbSeed(_db.DataSource);
        var company = await seed.CompanyAsync();
        var user = await seed.UserAsync("Agent");
        var store = new M365TenantStore(_db.DataSource);
        var room = Guid.NewGuid().ToString();
        var jane = Guid.NewGuid().ToString();
        await store.ReplaceMailboxesAsync(company, new[] { Row(room, "Room"), Row(jane, "Jane") }, DateTime.UtcNow, default);

        Assert.True(await store.SetMailboxExcludedAsync(company, room, true, user, default));
        Assert.True(await store.SetMailboxExcludedAsync(company, room, true, user, default)); // repeat = no-op

        // A sync replaces every mailbox row; the choice must stay.
        await store.ReplaceMailboxesAsync(company, new[] { Row(room, "Room renamed"), Row(jane, "Jane") }, DateTime.UtcNow, default);
        var rows = await store.GetMailboxesAsync(company, default);
        Assert.True(rows.Single(r => r.ObjectId == room).Excluded);
        Assert.False(rows.Single(r => r.ObjectId == jane).Excluded);

        Assert.True(await store.SetMailboxExcludedAsync(company, room, false, user, default));
        Assert.All(await store.GetMailboxesAsync(company, default), r => Assert.False(r.Excluded));
    }

    [PostgresFact]
    public async Task Only_a_synced_mailbox_of_the_company_can_be_excluded()
    {
        var seed = new DbSeed(_db.DataSource);
        var company = await seed.CompanyAsync();
        var other = await seed.CompanyAsync("Other Company");
        var user = await seed.UserAsync("Agent");
        var store = new M365TenantStore(_db.DataSource);
        var mailbox = Guid.NewGuid().ToString();
        await store.ReplaceMailboxesAsync(other, new[] { Row(mailbox, "Elsewhere") }, DateTime.UtcNow, default);

        Assert.False(await store.SetMailboxExcludedAsync(company, mailbox, true, user, default));
        Assert.False(await store.SetMailboxExcludedAsync(company, Guid.NewGuid().ToString(), true, user, default));
    }
}
