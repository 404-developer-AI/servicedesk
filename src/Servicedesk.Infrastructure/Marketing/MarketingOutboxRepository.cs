using Dapper;
using Npgsql;

namespace Servicedesk.Infrastructure.Marketing;

/// A row left in Sending: the worker stopped, or Microsoft 365 gave no clear
/// answer. Without a Graph id nothing was sent.
public sealed record InterruptedMarketingMessage(Guid Id, Guid MailingId, string? GraphMessageId);

/// The marketing outbox and the send hold of the mailbox.
public interface IMarketingOutboxRepository
{
    Task<MarketingSendGate> GetGateAsync(int maxPerDay, CancellationToken ct);
    /// Takes the next due mail. Service mail goes before marketing mail, and a
    /// mail that failed before goes after the others.
    Task<ClaimedMarketingMessage?> ClaimNextAsync(CancellationToken ct);
    /// Stored before the send call, so an interrupted send can be looked up.
    Task SaveDraftAsync(Guid messageId, string graphMessageId, string internetMessageId, byte[]? linkTokenHash, CancellationToken ct);
    Task MarkSentAsync(Guid messageId, CancellationToken ct);
    Task MarkSkippedAsync(Guid messageId, string reason, CancellationToken ct);
    /// Returns how many mails of the mailing failed in a row.
    Task<int> MarkFailedAsync(Guid messageId, string error, CancellationToken ct);
    /// Back in the queue; <paramref name="countAttempt"/> false = not the fault of this mail.
    Task RequeueAsync(Guid messageId, string error, bool countAttempt, CancellationToken ct);
    /// Nothing goes out until then. Returns the number of holds in a row.
    Task<int> HoldAsync(TimeSpan? duration, string reason, CancellationToken ct);
    Task<IReadOnlyList<InterruptedMarketingMessage>> ListInterruptedAsync(TimeSpan olderThan, CancellationToken ct);
}

public sealed class MarketingOutboxRepository : IMarketingOutboxRepository
{
    private readonly NpgsqlDataSource _dataSource;

    public MarketingOutboxRepository(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public async Task<MarketingSendGate> GetGateAsync(int maxPerDay, CancellationToken ct)
    {
        // The limit is reached when the maxPerDay-th most recent mail is less
        // than 24 hours old; there is room again when that one is.
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleAsync<(DateTime? Hold, string Reason, int Holds, DateTime? Daily)>(new CommandDefinition("""
            SELECT CASE WHEN hold_until_utc > now() THEN hold_until_utc END, hold_reason, consecutive_holds,
                   (SELECT m.sent_utc + interval '24 hours'
                    FROM (SELECT sent_utc FROM marketing_messages WHERE sent_utc > now() - interval '24 hours'
                          UNION ALL SELECT sent_utc FROM marketing_signups WHERE sent_utc > now() - interval '24 hours') m
                    ORDER BY m.sent_utc DESC OFFSET @skip LIMIT 1)
            FROM marketing_mailbox_state
            """, new { skip = maxPerDay - 1 }, cancellationToken: ct));
        return new MarketingSendGate(row.Hold, row.Hold is null ? "" : row.Reason, row.Holds, row.Daily);
    }

    public async Task<ClaimedMarketingMessage?> ClaimNextAsync(CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.QuerySingleOrDefaultAsync<ClaimedMarketingMessage>(new CommandDefinition($"""
            WITH due AS (
                SELECT m.id FROM marketing_messages m
                JOIN marketing_mailings g ON g.id = m.mailing_id
                JOIN marketing_categories c ON c.id = g.category_id
                WHERE m.state = 'Queued' AND g.state = 'Active' AND COALESCE(g.scheduled_utc, '-infinity') <= now()
                  AND (g.test_kind IS NULL OR m.variant IS NOT NULL)
                ORDER BY (c.kind = 'Service') DESC, m.attempts, g.confirmed_utc, m.id
                LIMIT 1
                FOR UPDATE OF m SKIP LOCKED
            ),
            claimed AS (
                UPDATE marketing_messages m
                SET state = 'Sending', claimed_utc = now(), attempts = m.attempts + 1, graph_message_id = NULL, internet_message_id = NULL
                FROM due WHERE m.id = due.id
                RETURNING m.id, m.mailing_id, m.subscriber_id, m.email, m.attempts, m.variant
            )
            SELECT k.id AS Id, k.mailing_id AS MailingId, g.name AS MailingName, k.email::text AS Email, k.attempts AS Attempts,
                   CASE WHEN k.variant = 'B' THEN g.subject_b ELSE g.subject END AS Subject,
                   CASE WHEN k.variant = 'B' THEN g.preheader_b ELSE g.preheader END AS Preheader, g.category_id AS CategoryId,
                   (CASE WHEN k.variant = 'B' THEN g.design_b ELSE g.design END)::text AS Design,
                   COALESCE(g.track_opens, FALSE) AS TrackOpens, COALESCE(g.track_clicks, FALSE) AS TrackClicks,
                   COALESCE(u.is_active AND u.marketing_enabled AND u.role_name IN ('Agent','Admin'), FALSE) AS SenderAllowed,
                   (s.id IS NOT NULL) AS OnList,
                   EXISTS (SELECT 1 FROM marketing_suppressions b WHERE b.email = k.email) AS Blocked,
                   (s.id IS NOT NULL AND {MarketingSql.ReachableForCategory}) AS Reachable,
                   COALESCE(s.first_name, '') AS FirstName, COALESCE(s.last_name, '') AS LastName, COALESCE(s.company_name, '') AS CompanyName
            FROM claimed k
            JOIN marketing_mailings g ON g.id = k.mailing_id
            JOIN marketing_categories c ON c.id = g.category_id
            LEFT JOIN marketing_subscribers s ON s.id = k.subscriber_id
            LEFT JOIN users u ON u.id = g.sent_by_user_id
            """, cancellationToken: ct));
    }

    public Task SaveDraftAsync(Guid messageId, string graphMessageId, string internetMessageId, byte[]? linkTokenHash, CancellationToken ct) => ExecAsync("""
        UPDATE marketing_messages SET graph_message_id = @graphMessageId, internet_message_id = @internetMessageId, link_token_hash = @linkTokenHash
        WHERE id = @messageId AND state = 'Sending'
        """, new { messageId, graphMessageId, internetMessageId = NormalizeId(internetMessageId), linkTokenHash }, ct);

    public Task MarkSentAsync(Guid messageId, CancellationToken ct) => ExecAsync("""
        WITH sent AS (
            UPDATE marketing_messages SET state = 'Sent', sent_utc = claimed_utc, last_error = ''
            WHERE id = @messageId AND state = 'Sending' RETURNING mailing_id
        ),
        calm AS (UPDATE marketing_mailbox_state SET consecutive_holds = 0 WHERE consecutive_holds <> 0)
        UPDATE marketing_mailings SET consecutive_failures = 0
        WHERE consecutive_failures <> 0 AND id IN (SELECT mailing_id FROM sent)
        """, new { messageId }, ct);

    public Task MarkSkippedAsync(Guid messageId, string reason, CancellationToken ct) => ExecAsync(
        "UPDATE marketing_messages SET state = 'Skipped', skip_reason = @reason WHERE id = @messageId AND state = 'Sending'",
        new { messageId, reason }, ct);

    public async Task<int> MarkFailedAsync(Guid messageId, string error, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteScalarAsync<int?>(new CommandDefinition("""
            WITH failed AS (
                UPDATE marketing_messages SET state = 'Failed', last_error = @error
                WHERE id = @messageId AND state = 'Sending' RETURNING mailing_id
            )
            UPDATE marketing_mailings SET consecutive_failures = consecutive_failures + 1
            WHERE id IN (SELECT mailing_id FROM failed) RETURNING consecutive_failures
            """, new { messageId, error = Trim(error) }, cancellationToken: ct)) ?? 0;
    }

    /// A mail of a mailing that was cancelled meanwhile is cancelled with it.
    public Task RequeueAsync(Guid messageId, string error, bool countAttempt, CancellationToken ct) => ExecAsync("""
        UPDATE marketing_messages m
        SET state = CASE WHEN g.state = 'Cancelled' THEN 'Cancelled' ELSE 'Queued' END,
            attempts = GREATEST(m.attempts - CASE WHEN @countAttempt THEN 0 ELSE 1 END, 0),
            graph_message_id = NULL, internet_message_id = NULL, last_error = @error
        FROM marketing_mailings g
        WHERE m.id = @messageId AND m.state = 'Sending' AND g.id = m.mailing_id
        """, new { messageId, countAttempt, error = Trim(error) }, ct);

    public async Task<int> HoldAsync(TimeSpan? duration, string reason, CancellationToken ct)
    {
        // Without an answer how long to wait: 1, 2, 4 … at most 30 minutes.
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteScalarAsync<int>(new CommandDefinition("""
            UPDATE marketing_mailbox_state
            SET hold_until_utc = now() + COALESCE(@duration, LEAST(30, power(2, LEAST(consecutive_holds, 5))) * interval '1 minute'),
                hold_reason = @reason, consecutive_holds = consecutive_holds + 1
            RETURNING consecutive_holds
            """, new { duration, reason }, cancellationToken: ct));
    }

    public async Task<IReadOnlyList<InterruptedMarketingMessage>> ListInterruptedAsync(TimeSpan olderThan, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return (await conn.QueryAsync<InterruptedMarketingMessage>(new CommandDefinition("""
            SELECT id AS Id, mailing_id AS MailingId, graph_message_id AS GraphMessageId FROM marketing_messages
            WHERE state = 'Sending' AND claimed_utc < now() - @olderThan ORDER BY claimed_utc LIMIT 20
            """, new { olderThan }, cancellationToken: ct))).AsList();
    }

    /// Message-IDs are stored and compared without their brackets.
    internal static string NormalizeId(string messageId) => messageId.Trim().Trim('<', '>');

    private static string Trim(string error) => error.Length <= 1000 ? error : error[..1000];

    private async Task ExecAsync(string sql, object args, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(sql, args, cancellationToken: ct));
    }
}
