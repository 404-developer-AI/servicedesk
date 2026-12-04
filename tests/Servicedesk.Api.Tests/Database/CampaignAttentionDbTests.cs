using Dapper;
using Servicedesk.Infrastructure.Access;
using Servicedesk.Infrastructure.Campaigns;
using Xunit;

namespace Servicedesk.Api.Tests.Database;

/// The red nav dot on real SQL: a customer answer or an expired timer without
/// a decision counts, a decision or an archived campaign clears it, a ticket
/// that is still waiting never counts, and tickets outside the caller's
/// queues are never counted.
[Collection(PostgresCollection.Name)]
public sealed class CampaignAttentionDbTests
{
    private readonly PostgresDatabase _db;

    public CampaignAttentionDbTests(PostgresDatabase db) => _db = db;

    private sealed record World(Guid Campaign, Guid QueueA, Guid TicketA, Guid TicketB, Guid Sender);

    /// Ticket A (queue A) answered after the send; ticket B (queue B) was
    /// mailed in a round whose pending-till is <paramref name="pendingTill"/>.
    private async Task<World> SeedAsync(DateTime pendingTill, bool answerA = true)
    {
        var seed = new DbSeed(_db.DataSource);
        var (queueA, status, priority) = await seed.TaxonomyAsync();
        var queueB = await seed.QueueAsync("Other");
        var ticketA = await seed.TicketAsync("Firewall A", await seed.ContactAsync(), queueA, status, priority);
        var ticketB = await seed.TicketAsync("Firewall B", await seed.ContactAsync(), queueB, status, priority);
        var sender = await seed.UserAsync("Admin");
        var campaign = await new CampaignRepository(_db.DataSource).CreateAsync(
            new NewCampaign("Firewall updates", "S", "<p>B</p>", null, null, null, sender), default);
        await new CampaignRecipientRepository(_db.DataSource).AddAsync(campaign, new[] { ticketA, ticketB },
            CampaignTicketSources.Selection, sender, QueueAccessScope.AdminScope, 500, default);
        await new CampaignOutboxRepository(_db.DataSource).EnqueueRoundAsync(
            new NewCampaignRound(campaign, CampaignRoundKinds.Initial, "S", "<p>B</p>", sender, "Admin", null, pendingTill),
            new[] { ticketA, ticketB }
                .Select(t => new NewCampaignMessage(t, CampaignMessageStates.Queued, null, "jane@example.test", "S", "<p>B</p>"))
                .ToList(),
            default);

        var sent = DateTime.UtcNow.AddHours(-2);
        await using var c = await _db.DataSource.OpenConnectionAsync();
        await c.ExecuteAsync(
            "UPDATE campaign_messages SET state = 'Sent', sent_utc = @sent WHERE campaign_id = @campaign",
            new { campaign, sent });
        if (answerA)
        {
            await c.ExecuteAsync("""
                INSERT INTO ticket_events (ticket_id, event_type, body_text, is_internal, created_utc)
                VALUES (@ticketA, 'PortalMessage', 'Fine by us', FALSE, @at)
                """, new { ticketA, at = sent.AddMinutes(10) });
        }
        return new World(campaign, queueA, ticketA, ticketB, sender);
    }

    private async Task<int> CountAsync(Guid campaign, QueueAccessScope scope)
    {
        var result = await new CampaignAttentionReader(_db.DataSource).ReadAsync(scope, DateTime.UtcNow, default);
        return result.ByCampaign.TryGetValue(campaign, out var n) ? n : 0;
    }

    [PostgresFact]
    public async Task An_answer_and_an_expired_timer_count_until_decided()
    {
        var w = await SeedAsync(pendingTill: DateTime.UtcNow.AddMinutes(-5));

        Assert.Equal(2, await CountAsync(w.Campaign, QueueAccessScope.AdminScope));

        await new CampaignRecipientRepository(_db.DataSource).SetDecisionAsync(
            w.Campaign, w.TicketA, CampaignDecisions.Approved, w.Sender, QueueAccessScope.AdminScope, default);

        Assert.Equal(1, await CountAsync(w.Campaign, QueueAccessScope.AdminScope));
    }

    [PostgresFact]
    public async Task Tickets_outside_the_callers_queues_never_count()
    {
        var w = await SeedAsync(pendingTill: DateTime.UtcNow.AddMinutes(-5));

        Assert.Equal(1, await CountAsync(w.Campaign, new QueueAccessScope(false, new HashSet<Guid> { w.QueueA })));
        Assert.Equal(0, await CountAsync(w.Campaign, new QueueAccessScope(false, new HashSet<Guid>())));
    }

    [PostgresFact]
    public async Task A_ticket_still_waiting_does_not_count()
    {
        var w = await SeedAsync(pendingTill: DateTime.UtcNow.AddDays(2), answerA: false);

        Assert.Equal(0, await CountAsync(w.Campaign, QueueAccessScope.AdminScope));
    }

    [PostgresFact]
    public async Task An_archived_campaign_does_not_count()
    {
        var w = await SeedAsync(pendingTill: DateTime.UtcNow.AddMinutes(-5));

        await new CampaignRepository(_db.DataSource).UpdateAsync(
            w.Campaign, new CampaignUpdate(State: CampaignStates.Archived), default);

        Assert.Equal(0, await CountAsync(w.Campaign, QueueAccessScope.AdminScope));
    }
}
