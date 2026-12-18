using Dapper;
using Npgsql;

namespace Servicedesk.Infrastructure.Marketing;

public sealed record MarketingInboxCursor(string Mailbox, DateTime? SinceUtc, string? DeltaLink);

/// The sent mail an inbound mail belongs to.
public sealed record MarketingMatch(Guid MessageId, Guid MailingId, string Email);

public sealed record NewMarketingInbound(
    string InternetMessageId, string GraphMessageId, string Mailbox, string FromAddress, string FromName, string Subject,
    string Snippet, DateTime ReceivedUtc, string Kind, string Reason, Guid? MessageId, Guid? TicketId);

/// What arrived in the marketing mailbox and what it did to a mailing.
public interface IMarketingInboxRepository
{
    /// The cursor of this mailbox. Another mailbox than before starts over
    /// from now: mail that was already there is never processed.
    Task<MarketingInboxCursor> GetCursorAsync(string mailbox, CancellationToken ct);
    Task SaveCursorAsync(string? deltaLink, string error, CancellationToken ct);
    Task<bool> IsKnownAsync(string internetMessageId, CancellationToken ct);
    Task AddAsync(NewMarketingInbound mail, CancellationToken ct);

    Task<MarketingMatch?> FindByMessageIdsAsync(IReadOnlyCollection<string> ids, CancellationToken ct);
    /// The last mail this address got in the past 30 days.
    Task<MarketingMatch?> FindLatestByAddressAsync(string email, CancellationToken ct);

    /// False when this mail was already known as undeliverable.
    Task<bool> MarkBouncedAsync(Guid messageId, string kind, string status, CancellationToken ct);
    /// Sent and undeliverable mails of a mailing since it was last resumed.
    Task<(int Sent, int Bounced)> CountBouncesAsync(Guid mailingId, CancellationToken ct);
    Task MarkAutoRepliedAsync(Guid messageId, CancellationToken ct);
    Task MarkRepliedAsync(Guid messageId, Guid? ticketId, CancellationToken ct);

    Task<IReadOnlyList<MarketingReviewItem>> ListReviewAsync(CancellationToken ct);
    Task<int> CountReviewAsync(CancellationToken ct);
    /// Takes an open review item; null when someone else just handled it.
    Task<(string Mailbox, string GraphMessageId, Guid? MessageId)?> TakeReviewAsync(Guid id, Guid userId, CancellationToken ct);
    Task ReopenReviewAsync(Guid id, CancellationToken ct);
    Task SetReviewTicketAsync(Guid id, Guid ticketId, CancellationToken ct);
    Task<(DateTime? PolledUtc, string Error)> GetInboxStatusAsync(CancellationToken ct);
}

public sealed class MarketingInboxRepository : IMarketingInboxRepository
{
    private readonly NpgsqlDataSource _dataSource;

    public MarketingInboxRepository(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public async Task<MarketingInboxCursor> GetCursorAsync(string mailbox, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.QuerySingleAsync<MarketingInboxCursor>(new CommandDefinition("""
            UPDATE marketing_mailbox_state
            SET inbox_since_utc  = CASE WHEN inbox_mailbox = @mailbox THEN inbox_since_utc ELSE now() END,
                inbox_delta_link = CASE WHEN inbox_mailbox = @mailbox THEN inbox_delta_link END,
                inbox_mailbox    = @mailbox
            RETURNING inbox_mailbox AS Mailbox, inbox_since_utc AS SinceUtc, inbox_delta_link AS DeltaLink
            """, new { mailbox }, cancellationToken: ct));
    }

    public Task SaveCursorAsync(string? deltaLink, string error, CancellationToken ct) => ExecAsync("""
        UPDATE marketing_mailbox_state SET inbox_delta_link = @deltaLink, inbox_polled_utc = now(), inbox_error = @error
        """, new { deltaLink, error = Cut(error, 1000) }, ct);

    public async Task<bool> IsKnownAsync(string internetMessageId, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteScalarAsync<bool>(new CommandDefinition(
            "SELECT EXISTS (SELECT 1 FROM marketing_inbound WHERE internet_message_id = @internetMessageId)",
            new { internetMessageId }, cancellationToken: ct));
    }

    public Task AddAsync(NewMarketingInbound m, CancellationToken ct) => ExecAsync("""
        INSERT INTO marketing_inbound (internet_message_id, graph_message_id, mailbox, from_address, from_name, subject, snippet,
                                       received_utc, kind, reason, message_id, ticket_id)
        VALUES (@InternetMessageId, @GraphMessageId, @Mailbox, @from, @name, @subject, @snippet,
                @ReceivedUtc, @Kind, @Reason, @MessageId, @TicketId)
        ON CONFLICT (internet_message_id) DO NOTHING
        """, new
    {
        m.InternetMessageId, m.GraphMessageId, m.Mailbox, m.ReceivedUtc, m.Kind, m.Reason, m.MessageId, m.TicketId,
        from = Cut(m.FromAddress, 320), name = Cut(m.FromName, 200), subject = Cut(m.Subject, 500), snippet = Cut(m.Snippet, 500),
    }, ct);

    public Task<MarketingMatch?> FindByMessageIdsAsync(IReadOnlyCollection<string> ids, CancellationToken ct)
        => ids.Count == 0 ? Task.FromResult<MarketingMatch?>(null) : MatchAsync("m.internet_message_id = ANY(@ids)", new { ids = ids.ToArray() }, ct);

    public Task<MarketingMatch?> FindLatestByAddressAsync(string email, CancellationToken ct)
        => MatchAsync("m.email = @email::citext AND m.sent_utc > now() - interval '30 days'", new { email }, ct);

    private async Task<MarketingMatch?> MatchAsync(string where, object args, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.QueryFirstOrDefaultAsync<MarketingMatch>(new CommandDefinition($"""
            SELECT m.id AS MessageId, m.mailing_id AS MailingId, m.email::text AS Email FROM marketing_messages m
            WHERE {where} ORDER BY m.sent_utc DESC NULLS LAST LIMIT 1
            """, args, cancellationToken: ct));
    }

    public async Task<bool> MarkBouncedAsync(Guid messageId, string kind, string status, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteAsync(new CommandDefinition("""
            UPDATE marketing_messages SET bounce_kind = @kind, bounce_status = @status, bounced_utc = now()
            WHERE id = @messageId AND bounced_utc IS NULL
            """, new { messageId, kind, status }, cancellationToken: ct)) > 0;
    }

    public async Task<(int Sent, int Bounced)> CountBouncesAsync(Guid mailingId, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.QuerySingleAsync<(int, int)>(new CommandDefinition("""
            SELECT count(*)::int, (count(*) FILTER (WHERE m.bounced_utc IS NOT NULL))::int
            FROM marketing_messages m JOIN marketing_mailings g ON g.id = m.mailing_id
            WHERE m.mailing_id = @mailingId AND m.state = 'Sent' AND m.sent_utc >= COALESCE(g.resumed_utc, '-infinity')
            """, new { mailingId }, cancellationToken: ct));
    }

    public Task MarkAutoRepliedAsync(Guid messageId, CancellationToken ct) => ExecAsync(
        "UPDATE marketing_messages SET auto_replied_utc = COALESCE(auto_replied_utc, now()) WHERE id = @messageId", new { messageId }, ct);

    public Task MarkRepliedAsync(Guid messageId, Guid? ticketId, CancellationToken ct) => ExecAsync("""
        UPDATE marketing_messages SET replied_utc = COALESCE(replied_utc, now()), reply_ticket_id = COALESCE(reply_ticket_id, @ticketId)
        WHERE id = @messageId
        """, new { messageId, ticketId }, ct);

    // ---- review -----------------------------------------------------------------

    public async Task<IReadOnlyList<MarketingReviewItem>> ListReviewAsync(CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return (await conn.QueryAsync<MarketingReviewItem>(new CommandDefinition("""
            SELECT i.id AS Id, i.from_address AS FromAddress, i.from_name AS FromName, i.subject AS Subject, i.snippet AS Snippet,
                   i.received_utc AS ReceivedUtc, i.reason AS Reason, g.name AS MailingName, g.id AS MailingId
            FROM marketing_inbound i
            LEFT JOIN marketing_messages m ON m.id = i.message_id
            LEFT JOIN marketing_mailings g ON g.id = m.mailing_id
            WHERE i.kind = 'Review' AND i.handled_utc IS NULL
            ORDER BY i.received_utc DESC, i.id LIMIT 200
            """, cancellationToken: ct))).AsList();
    }

    public async Task<int> CountReviewAsync(CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT count(*)::int FROM marketing_inbound WHERE kind = 'Review' AND handled_utc IS NULL", cancellationToken: ct));
    }

    public async Task<(string Mailbox, string GraphMessageId, Guid? MessageId)?> TakeReviewAsync(Guid id, Guid userId, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        var rows = (await conn.QueryAsync<(string, string, Guid?)>(new CommandDefinition("""
            UPDATE marketing_inbound SET handled_utc = now(), handled_by_user_id = @userId
            WHERE id = @id AND kind = 'Review' AND handled_utc IS NULL
            RETURNING mailbox, graph_message_id, message_id
            """, new { id, userId }, cancellationToken: ct))).AsList();
        return rows.Count == 0 ? null : rows[0];
    }

    public Task ReopenReviewAsync(Guid id, CancellationToken ct) => ExecAsync(
        "UPDATE marketing_inbound SET handled_utc = NULL, handled_by_user_id = NULL WHERE id = @id AND ticket_id IS NULL", new { id }, ct);

    public Task SetReviewTicketAsync(Guid id, Guid ticketId, CancellationToken ct) => ExecAsync(
        "UPDATE marketing_inbound SET ticket_id = @ticketId WHERE id = @id", new { id, ticketId }, ct);

    public async Task<(DateTime? PolledUtc, string Error)> GetInboxStatusAsync(CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.QuerySingleAsync<(DateTime?, string)>(new CommandDefinition(
            "SELECT inbox_polled_utc, inbox_error FROM marketing_mailbox_state", cancellationToken: ct));
    }

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..max];

    private async Task ExecAsync(string sql, object args, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(sql, args, cancellationToken: ct));
    }
}
