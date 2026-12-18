using Dapper;
using Npgsql;

namespace Servicedesk.Infrastructure.Marketing;

/// The sent mail behind a link token.
public sealed class MarketingLinkedMessage
{
    public Guid MessageId { get; set; }
    public Guid MailingId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string CompanyName { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string Design { get; set; } = string.Empty;

    public MarketingRecipient Recipient => new(Email, FirstName, LastName, CompanyName);
}

/// People and clicks per link; automatic clicks are left out.
public sealed record MarketingLinkClicks(string Target, int People, int Clicks);

/// The address list in numbers; the last two count 30 days.
public sealed record MarketingListNumbers(int Total, int Reachable, int Added, int Unsubscribed);

/// Opens, clicks and ticket buttons of sent mails.
public interface IMarketingTrackingRepository
{
    Task<MarketingLinkedMessage?> FindAsync(byte[] tokenHash, CancellationToken ct);
    /// Opens and clicks right after sending come from mail scanners:
    /// within <paramref name="scannerSeconds"/> they don't count.
    Task RecordOpenAsync(byte[] tokenHash, int scannerSeconds, CancellationToken ct);
    Task RecordClickAsync(Guid messageId, string target, int scannerSeconds, CancellationToken ct);
    Task<IReadOnlyList<MarketingLinkClicks>> ListClicksAsync(Guid mailingId, CancellationToken ct);
    Task<MarketingListNumbers> GetListNumbersAsync(CancellationToken ct);

    /// The ticket this button already made for this recipient.
    Task<long?> GetTicketNumberAsync(Guid messageId, string blockId, CancellationToken ct);
    /// False = already requested, or being handled right now.
    Task<bool> ClaimTicketAsync(Guid messageId, string blockId, CancellationToken ct);
    Task SetTicketAsync(Guid messageId, string blockId, Guid ticketId, CancellationToken ct);
    Task ReleaseTicketAsync(Guid messageId, string blockId, CancellationToken ct);
}

public sealed class MarketingTrackingRepository : IMarketingTrackingRepository
{
    /// A person never clicks more; stops one link from filling the table.
    private const int MaxClicksPerMail = 200;

    private readonly NpgsqlDataSource _dataSource;

    public MarketingTrackingRepository(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public async Task<MarketingLinkedMessage?> FindAsync(byte[] tokenHash, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.QuerySingleOrDefaultAsync<MarketingLinkedMessage>(new CommandDefinition("""
            SELECT m.id AS MessageId, m.mailing_id AS MailingId, m.email::text AS Email, COALESCE(s.first_name, '') AS FirstName,
                   COALESCE(s.last_name, '') AS LastName, COALESCE(s.company_name, '') AS CompanyName,
                   CASE WHEN m.variant = 'B' THEN g.subject_b ELSE g.subject END AS Subject,
                   (CASE WHEN m.variant = 'B' THEN g.design_b ELSE g.design END)::text AS Design
            FROM marketing_messages m
            JOIN marketing_mailings g ON g.id = m.mailing_id
            LEFT JOIN marketing_subscribers s ON s.id = m.subscriber_id
            WHERE m.link_token_hash = @tokenHash AND g.design IS NOT NULL
            """, new { tokenHash }, cancellationToken: ct));
    }

    public Task RecordOpenAsync(byte[] tokenHash, int scannerSeconds, CancellationToken ct) => ExecAsync("""
        UPDATE marketing_messages m SET opened_utc = now()
        FROM marketing_mailings g
        WHERE m.link_token_hash = @tokenHash AND m.opened_utc IS NULL AND g.id = m.mailing_id AND g.track_opens
          AND COALESCE(m.sent_utc, m.claimed_utc) < now() - make_interval(secs => @scannerSeconds)
        """, new { tokenHash, scannerSeconds }, ct);

    public async Task RecordClickAsync(Guid messageId, string target, int scannerSeconds, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        // The row lock makes a burst of clicks count one by one.
        var tracked = await conn.ExecuteScalarAsync<bool?>(new CommandDefinition("""
            SELECT g.track_clicks AND (SELECT count(*) FROM marketing_clicks c WHERE c.message_id = m.id) < @MaxClicksPerMail
            FROM marketing_messages m JOIN marketing_mailings g ON g.id = m.mailing_id
            WHERE m.id = @messageId FOR UPDATE OF m
            """, new { messageId, MaxClicksPerMail }, tx, cancellationToken: ct));
        if (tracked is not true) return;
        await conn.ExecuteAsync(new CommandDefinition("""
            INSERT INTO marketing_clicks (message_id, target, automatic)
            SELECT m.id, @target, COALESCE(m.sent_utc, m.claimed_utc) >= now() - make_interval(secs => @scannerSeconds)
            FROM marketing_messages m WHERE m.id = @messageId
            """, new { messageId, target, scannerSeconds }, tx, cancellationToken: ct));
        // Three different links within five seconds: a scanner, not a person.
        await conn.ExecuteAsync(new CommandDefinition("""
            UPDATE marketing_clicks SET automatic = TRUE
            WHERE message_id = @messageId AND clicked_utc > now() - interval '5 seconds'
              AND (SELECT count(DISTINCT target) FROM marketing_clicks
                   WHERE message_id = @messageId AND clicked_utc > now() - interval '5 seconds') >= 3
            """, new { messageId }, tx, cancellationToken: ct));
        await conn.ExecuteAsync(new CommandDefinition("""
            UPDATE marketing_messages
            SET clicked_utc = (SELECT min(clicked_utc) FROM marketing_clicks WHERE message_id = @messageId AND NOT automatic)
            WHERE id = @messageId
            """, new { messageId }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<MarketingLinkClicks>> ListClicksAsync(Guid mailingId, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return (await conn.QueryAsync<MarketingLinkClicks>(new CommandDefinition("""
            SELECT c.target AS Target, count(DISTINCT c.message_id)::int AS People, count(*)::int AS Clicks
            FROM marketing_clicks c JOIN marketing_messages m ON m.id = c.message_id
            WHERE m.mailing_id = @mailingId AND NOT c.automatic GROUP BY c.target
            """, new { mailingId }, cancellationToken: ct))).AsList();
    }

    public async Task<MarketingListNumbers> GetListNumbersAsync(CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.QuerySingleAsync<MarketingListNumbers>(new CommandDefinition("""
            SELECT count(*)::int AS Total,
                   (count(*) FILTER (WHERE
                        NOT EXISTS (SELECT 1 FROM marketing_suppressions b WHERE b.email = s.email)
                        AND NOT EXISTS (SELECT 1 FROM marketing_opt_outs o WHERE o.email = s.email AND o.category_id IS NULL)))::int AS Reachable,
                   (count(*) FILTER (WHERE s.created_utc > now() - interval '30 days'))::int AS Added,
                   (SELECT count(DISTINCT o.email)::int FROM marketing_opt_outs o
                    WHERE o.source = 'Recipient' AND o.created_utc > now() - interval '30 days') AS Unsubscribed
            FROM marketing_subscribers s
            """, cancellationToken: ct));
    }

    // ---- ticket buttons -----------------------------------------------------------

    public async Task<long?> GetTicketNumberAsync(Guid messageId, string blockId, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteScalarAsync<long?>(new CommandDefinition("""
            SELECT t.number FROM marketing_ticket_requests r JOIN tickets t ON t.id = r.ticket_id
            WHERE r.message_id = @messageId AND r.block_id = @blockId
            """, new { messageId, blockId }, cancellationToken: ct));
    }

    public async Task<bool> ClaimTicketAsync(Guid messageId, string blockId, CancellationToken ct)
    {
        // A claim without a ticket after two minutes was interrupted.
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteAsync(new CommandDefinition("""
            INSERT INTO marketing_ticket_requests AS r (message_id, block_id) VALUES (@messageId, @blockId)
            ON CONFLICT (message_id, block_id) DO UPDATE SET created_utc = now()
            WHERE r.ticket_id IS NULL AND r.created_utc < now() - interval '2 minutes'
            """, new { messageId, blockId }, cancellationToken: ct)) > 0;
    }

    public Task SetTicketAsync(Guid messageId, string blockId, Guid ticketId, CancellationToken ct) => ExecAsync(
        "UPDATE marketing_ticket_requests SET ticket_id = @ticketId WHERE message_id = @messageId AND block_id = @blockId",
        new { messageId, blockId, ticketId }, ct);

    public Task ReleaseTicketAsync(Guid messageId, string blockId, CancellationToken ct) => ExecAsync(
        "DELETE FROM marketing_ticket_requests WHERE message_id = @messageId AND block_id = @blockId AND ticket_id IS NULL",
        new { messageId, blockId }, ct);

    private async Task ExecAsync(string sql, object args, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(sql, args, cancellationToken: ct));
    }
}
