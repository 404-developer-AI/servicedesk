using Dapper;
using Servicedesk.Infrastructure.Persistence.Tickets;
using Xunit;

namespace Servicedesk.Api.Tests.Database;

/// Splitting a mail off a ticket puts the new ticket in the queue the agent
/// picked (no preselected default queue), with a status that respects that
/// queue's allowed list.
[Collection(PostgresCollection.Name)]
public sealed class TicketSplitQueueDbTests
{
    private readonly PostgresDatabase _db;

    public TicketSplitQueueDbTests(PostgresDatabase db) => _db = db;

    [PostgresFact]
    public async Task New_ticket_lands_in_the_chosen_queue()
    {
        var seed = new DbSeed(_db.DataSource);
        var (sourceQueue, status, priority, sourceId, mailEventId, agent) = await SourceAsync(seed);
        var chosen = await seed.QueueAsync("Chosen");

        var result = await Split(sourceId, mailEventId, chosen, agent);

        Assert.True(result!.Success);
        var (queue, _) = await ReadAsync(result.NewTicketId!.Value);
        Assert.Equal(chosen, queue);
        Assert.NotEqual(sourceQueue, queue);
    }

    [PostgresFact]
    public async Task Status_outside_the_chosen_queue_uses_its_default()
    {
        var seed = new DbSeed(_db.DataSource);
        var (_, _, _, sourceId, mailEventId, agent) = await SourceAsync(seed);
        var allowed = await seed.StatusAsync();
        var scoped = await seed.QueueAsync("Scoped");
        await using (var c = await _db.DataSource.OpenConnectionAsync())
            await c.ExecuteAsync(
                "UPDATE queues SET allowed_status_ids = ARRAY[@allowed]::uuid[], default_status_id = @allowed WHERE id = @scoped",
                new { allowed, scoped });

        var result = await Split(sourceId, mailEventId, scoped, agent);

        var (_, newStatus) = await ReadAsync(result!.NewTicketId!.Value);
        Assert.Equal(allowed, newStatus);
    }

    [PostgresFact]
    public async Task An_inactive_queue_is_refused_and_nothing_is_written()
    {
        var seed = new DbSeed(_db.DataSource);
        var (_, _, _, sourceId, mailEventId, agent) = await SourceAsync(seed);
        var inactive = await seed.QueueAsync("Inactive");
        await using var c = await _db.DataSource.OpenConnectionAsync();
        await c.ExecuteAsync("UPDATE queues SET is_active = FALSE WHERE id = @inactive", new { inactive });

        var result = await Split(sourceId, mailEventId, inactive, agent);

        Assert.False(result!.Success);
        Assert.Equal(SplitFailureReason.QueueNotFound, result.FailureReason);
        Assert.Equal(0, await c.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM tickets WHERE split_from_ticket_id = @sourceId", new { sourceId }));
    }

    private async Task<(Guid Queue, Guid Status, Guid Priority, Guid TicketId, long MailEventId, Guid Agent)>
        SourceAsync(DbSeed seed)
    {
        var (queue, status, priority) = await seed.TaxonomyAsync();
        // Split needs a default status + priority; a fresh test database only
        // seeds the statuses.
        await using (var c = await _db.DataSource.OpenConnectionAsync())
            await c.ExecuteAsync("""
                UPDATE statuses SET is_default = TRUE WHERE id = @status;
                UPDATE priorities SET is_default = TRUE WHERE id = @priority;
                """, new { status, priority });
        var ticketId = await seed.TicketAsync("Two questions", await seed.ContactAsync(), queue, status, priority);
        var mailEventId = await seed.EventAsync(ticketId, "MailReceived", isInternal: false, body: "Second question");
        return (queue, status, priority, ticketId, mailEventId, await seed.UserAsync());
    }

    private Task<SplitResult?> Split(Guid sourceId, long mailEventId, Guid queueId, Guid agent) =>
        TriggerWriteKit.Tickets(_db.DataSource).SplitAsync(
            sourceId, mailEventId, "Second question", queueId, agent, null, null, default);

    private async Task<(Guid Queue, Guid Status)> ReadAsync(Guid ticketId)
    {
        await using var c = await _db.DataSource.OpenConnectionAsync();
        return await c.QuerySingleAsync<(Guid, Guid)>(
            "SELECT queue_id, status_id FROM tickets WHERE id = @ticketId", new { ticketId });
    }
}
