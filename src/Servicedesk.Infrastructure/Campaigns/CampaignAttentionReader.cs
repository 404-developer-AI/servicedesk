using Dapper;
using Npgsql;
using Servicedesk.Infrastructure.Access;

namespace Servicedesk.Infrastructure.Campaigns;

/// Tickets that need an agent's attention, per campaign: the dashboard's
/// "Needs attention" (<see cref="CampaignRecipientState"/> ReplyReceived or
/// TimerExpired, no decision yet), counted over every campaign that is not
/// archived. Drives the red nav dot and the per-campaign count on the list.
public sealed record CampaignAttention(int Total, IReadOnlyDictionary<Guid, int> ByCampaign);

public interface ICampaignAttentionReader
{
    Task<CampaignAttention> ReadAsync(QueueAccessScope scope, DateTime nowUtc, CancellationToken ct);
}

/// Derived at read time like the dashboard — nothing is written per ticket
/// change, and an agent decision clears the ticket from the count. Rows
/// outside the caller's queues never count (a dot must never point at
/// tickets the user cannot open). The predicate mirrors
/// <see cref="CampaignRecipientState.Derive"/>: a reply after the first
/// successful send wins; otherwise the latest outbox row must not be in
/// flight or failed and the latest sent round's pending-till must have
/// passed. Both laterals are the shared <see cref="CampaignSql"/> ones, so
/// "reply received" means the same thing here as on the dashboard.
public sealed class CampaignAttentionReader : ICampaignAttentionReader
{
    private readonly NpgsqlDataSource _dataSource;

    public CampaignAttentionReader(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public async Task<CampaignAttention> ReadAsync(QueueAccessScope scope, DateTime nowUtc, CancellationToken ct)
    {
        var sql = $"""
            SELECT ct.campaign_id AS CampaignId, COUNT(*)::int AS Count
            FROM campaign_tickets ct
            JOIN campaigns c ON c.id = ct.campaign_id AND c.state <> 'Archived'
            JOIN tickets t ON t.id = ct.ticket_id AND t.is_deleted = FALSE
            {CampaignSql.SentLateral("ct.campaign_id", "ct.ticket_id", "fs")}
            LEFT JOIN LATERAL (
                SELECT m.state
                FROM campaign_messages m
                WHERE m.campaign_id = ct.campaign_id AND m.ticket_id = ct.ticket_id
                ORDER BY m.created_utc DESC
                LIMIT 1
            ) lm ON TRUE
            {CampaignSql.ReplyLateral("t.id", "fs.first_sent", "rep")}
            WHERE ct.decision IS NULL
              AND fs.first_sent IS NOT NULL
              AND {scope.SqlPredicate("t.queue_id")}
              AND (rep.created_utc IS NOT NULL
                   OR (lm.state NOT IN ('Queued', 'Sending', 'Failed')
                       AND fs.pending_till IS NOT NULL AND fs.pending_till <= @nowUtc))
            GROUP BY ct.campaign_id
            """;

        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<(Guid CampaignId, int Count)>(new CommandDefinition(
            sql, scope.Parameters(new { nowUtc }), cancellationToken: ct));
        var byCampaign = rows.ToDictionary(r => r.CampaignId, r => r.Count);
        return new CampaignAttention(byCampaign.Values.Sum(), byCampaign);
    }
}
