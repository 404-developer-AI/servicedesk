using Dapper;
using Npgsql;
using Servicedesk.Infrastructure.Security;

namespace Servicedesk.Infrastructure.Marketing;

/// Sign-ups from the public forms, and the outbox of their confirmation mails.
public interface IMarketingSignupRepository
{
    Task<MarketingSignupResult> AddAsync(Guid formId, MarketingSignupInput input, int maxPerHour, CancellationToken ct);
    /// Null for an unknown, expired or malformed token.
    Task<MarketingSignupView?> FindAsync(string? token, int linkDays, CancellationToken ct);
    /// Puts the address on the list with the tags of the form, and subscribes
    /// it to the category. Returns the address the first time, "" when it was
    /// confirmed before, null for a link that does not work (any more).
    Task<string?> ConfirmAsync(string? token, int linkDays, CancellationToken ct);

    Task<ClaimedMarketingSignup?> ClaimNextAsync(CancellationToken ct);
    /// Stored before the send call, so an interrupted send can be looked up.
    Task SaveDraftAsync(Guid id, string graphMessageId, string internetMessageId, byte[] tokenHash, CancellationToken ct);
    Task MarkSentAsync(Guid id, CancellationToken ct);
    Task MarkFailedAsync(Guid id, string error, CancellationToken ct);
    Task RequeueAsync(Guid id, string error, CancellationToken ct);
    Task<IReadOnlyList<(Guid Id, string? GraphMessageId)>> ListInterruptedAsync(TimeSpan olderThan, CancellationToken ct);
    /// The confirmation mail could not be delivered. False = not one of ours.
    Task<bool> MarkUndeliverableAsync(IReadOnlyCollection<string> messageIds, string status, CancellationToken ct);
    /// Removes what was never confirmed in time, and confirmed sign-ups whose
    /// address is no longer on the list.
    Task<int> PurgeAsync(int linkDays, CancellationToken ct);
}

public sealed class MarketingSignupRepository : IMarketingSignupRepository
{
    private readonly NpgsqlDataSource _dataSource;

    public MarketingSignupRepository(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public async Task<MarketingSignupResult> AddAsync(Guid formId, MarketingSignupInput input, int maxPerHour, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        // One at a time, so the limits also hold for a burst.
        await conn.ExecuteAsync(new CommandDefinition("SELECT pg_advisory_xact_lock(hashtext('marketing_signups'))", transaction: tx, cancellationToken: ct));
        var (found, lastHour, quiet) = await conn.QuerySingleAsync<(bool, int, bool)>(new CommandDefinition("""
            SELECT EXISTS (SELECT 1 FROM marketing_forms WHERE id = @formId AND is_active),
                   (SELECT count(*)::int FROM marketing_signups WHERE created_utc > now() - interval '1 hour'),
                   EXISTS (SELECT 1 FROM marketing_suppressions WHERE email = @Email::citext)
                   OR EXISTS (SELECT 1 FROM marketing_signups WHERE email = @Email::citext AND form_id = @formId AND state <> 'Confirmed'
                                                               AND created_utc > now() - interval '10 minutes')
                   OR (SELECT count(*) FROM marketing_signups WHERE email = @Email::citext AND created_utc > now() - interval '24 hours') >= 3
            """, new { formId, input.Email }, tx, cancellationToken: ct));
        if (!found) return MarketingSignupResult.NotFound;
        // The limit first: its answer must not depend on the address.
        if (lastHour >= maxPerHour) return MarketingSignupResult.Busy;
        // A blocked address, or someone who keeps asking mails for an address
        // (perhaps not their own), gets no mail and the page says nothing about it.
        if (quiet) return MarketingSignupResult.Accepted;
        await conn.ExecuteAsync(new CommandDefinition("""
            INSERT INTO marketing_signups (form_id, form_name, email, first_name, last_name, company_name, consent_text)
            SELECT f.id, f.name::text, @Email, CASE WHEN f.ask_name THEN @FirstName ELSE '' END, CASE WHEN f.ask_name THEN @LastName ELSE '' END,
                   CASE WHEN f.ask_company THEN @CompanyName ELSE '' END, concat_ws(chr(10), f.texts->>'title', f.texts->>'intro', f.texts->>'consent')
            FROM marketing_forms f WHERE f.id = @formId
            """, new { formId, input.Email, input.FirstName, input.LastName, input.CompanyName }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return MarketingSignupResult.Accepted;
    }

    /// The form must still exist; switching it off only stops new sign-ups.
    private const string ByToken = """
        FROM marketing_signups s JOIN marketing_forms f ON f.id = s.form_id
        WHERE s.token_hash = @hash AND s.created_utc > now() - make_interval(days => @linkDays)
        """;

    public async Task<MarketingSignupView?> FindAsync(string? token, int linkDays, CancellationToken ct)
    {
        if (LinkTokenCodec.HashForLookup(token) is not { } hash) return null;
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<(string Email, bool Confirmed, string? Texts)>(new CommandDefinition(
            $"SELECT s.email::text, s.state = 'Confirmed', f.texts::text {ByToken}", new { hash, linkDays }, cancellationToken: ct));
        return row.Texts is null ? null : new MarketingSignupView(row.Email, row.Confirmed, MarketingFormRepository.ReadTexts(row.Texts));
    }

    public async Task<string?> ConfirmAsync(string? token, int linkDays, CancellationToken ct)
    {
        if (LinkTokenCodec.HashForLookup(token) is not { } hash) return null;
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<(Guid Id, string Email, bool Confirmed)>(new CommandDefinition(
            $"SELECT s.id, s.email::text, s.state = 'Confirmed' {ByToken} FOR UPDATE OF s", new { hash, linkDays }, tx, cancellationToken: ct));
        if (row.Id == Guid.Empty) return null;
        // Only the first time: later it must not undo an unsubscribe.
        if (row.Confirmed) return "";

        // What is known already stays; empty fields are filled.
        var p = new { row.Id };
        await conn.ExecuteAsync(new CommandDefinition("""
            WITH signup AS (
                UPDATE marketing_signups SET state = 'Confirmed', confirmed_utc = now() WHERE id = @Id RETURNING *
            ),
            person AS (
                INSERT INTO marketing_subscribers AS p (email, first_name, last_name, company_name, consent_basis, consent_note, source)
                SELECT s.email, s.first_name, s.last_name, s.company_name, 'Consent', 'Signed up with the form ' || s.form_name, 'Form' FROM signup s
                ON CONFLICT (email) DO UPDATE SET
                    first_name = CASE WHEN p.first_name = '' AND p.last_name = '' THEN EXCLUDED.first_name ELSE p.first_name END,
                    last_name = CASE WHEN p.first_name = '' AND p.last_name = '' THEN EXCLUDED.last_name ELSE p.last_name END,
                    company_name = CASE WHEN p.company_name = '' THEN EXCLUDED.company_name ELSE p.company_name END,
                    consent_note = CASE WHEN p.consent_basis = 'Consent' AND p.consent_note <> '' THEN p.consent_note ELSE EXCLUDED.consent_note END,
                    consent_basis = 'Consent', updated_utc = now()
                RETURNING p.id
            )
            INSERT INTO marketing_subscriber_tags (subscriber_id, tag_id)
            SELECT person.id, t.tag_id FROM person CROSS JOIN signup JOIN marketing_form_tags t ON t.form_id = signup.form_id
            ON CONFLICT DO NOTHING
            """, p, tx, cancellationToken: ct));
        // They ask for this category only. "Unsubscribed from everything"
        // becomes unsubscribed from every other category. A block stays.
        await conn.ExecuteAsync(new CommandDefinition("""
            INSERT INTO marketing_opt_outs (email, category_id, source, created_by_user_id, created_utc)
            SELECT o.email, c.id, o.source, o.created_by_user_id, o.created_utc
            FROM marketing_signups s
            JOIN marketing_forms f ON f.id = s.form_id
            JOIN marketing_opt_outs o ON o.email = s.email AND o.category_id IS NULL
            JOIN marketing_categories c ON c.kind = 'Marketing' AND c.id <> f.category_id
            WHERE s.id = @Id
            ON CONFLICT DO NOTHING
            """, p, tx, cancellationToken: ct));
        await conn.ExecuteAsync(new CommandDefinition("""
            DELETE FROM marketing_opt_outs o USING marketing_signups s, marketing_forms f
            WHERE s.id = @Id AND f.id = s.form_id AND o.email = s.email AND (o.category_id IS NULL OR o.category_id = f.category_id)
            """, p, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return row.Email;
    }

    // ---- confirmation mails --------------------------------------------------------

    public async Task<ClaimedMarketingSignup?> ClaimNextAsync(CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<(Guid Id, string Email, int Attempts, string? Texts)>(new CommandDefinition("""
            WITH due AS (
                SELECT s.id, f.texts FROM marketing_signups s JOIN marketing_forms f ON f.id = s.form_id
                WHERE s.state = 'Queued' ORDER BY s.attempts, s.created_utc LIMIT 1 FOR UPDATE OF s SKIP LOCKED
            )
            UPDATE marketing_signups s SET state = 'Sending', claimed_utc = now(), attempts = s.attempts + 1, graph_message_id = NULL, internet_message_id = NULL
            FROM due WHERE s.id = due.id
            RETURNING s.id, s.email::text, s.attempts, due.texts::text
            """, cancellationToken: ct));
        return row.Texts is null ? null : new ClaimedMarketingSignup(row.Id, row.Email, row.Attempts, MarketingFormRepository.ReadTexts(row.Texts));
    }

    public Task SaveDraftAsync(Guid id, string graphMessageId, string internetMessageId, byte[] tokenHash, CancellationToken ct) => ExecAsync("""
        UPDATE marketing_signups SET graph_message_id = @graphMessageId, internet_message_id = @messageId, token_hash = @tokenHash
        WHERE id = @id AND state = 'Sending'
        """, new { id, graphMessageId, messageId = MarketingOutboxRepository.NormalizeId(internetMessageId), tokenHash }, ct);

    public Task MarkSentAsync(Guid id, CancellationToken ct) => ExecAsync("""
        WITH calm AS (UPDATE marketing_mailbox_state SET consecutive_holds = 0 WHERE consecutive_holds <> 0)
        UPDATE marketing_signups SET state = 'Sent', sent_utc = claimed_utc, last_error = '' WHERE id = @id AND state = 'Sending'
        """, new { id }, ct);

    public Task MarkFailedAsync(Guid id, string error, CancellationToken ct) => ExecAsync(
        "UPDATE marketing_signups SET state = 'Failed', last_error = left(@error, 1000) WHERE id = @id AND state = 'Sending'", new { id, error }, ct);

    public Task RequeueAsync(Guid id, string error, CancellationToken ct) => ExecAsync("""
        UPDATE marketing_signups SET state = 'Queued', last_error = left(@error, 1000), graph_message_id = NULL, internet_message_id = NULL
        WHERE id = @id AND state = 'Sending'
        """, new { id, error }, ct);

    public async Task<IReadOnlyList<(Guid Id, string? GraphMessageId)>> ListInterruptedAsync(TimeSpan olderThan, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return (await conn.QueryAsync<(Guid, string?)>(new CommandDefinition("""
            SELECT id, graph_message_id FROM marketing_signups
            WHERE state = 'Sending' AND claimed_utc < now() - @olderThan ORDER BY claimed_utc LIMIT 20
            """, new { olderThan }, cancellationToken: ct))).AsList();
    }

    public async Task<bool> MarkUndeliverableAsync(IReadOnlyCollection<string> messageIds, string status, CancellationToken ct)
    {
        if (messageIds.Count == 0) return false;
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteAsync(new CommandDefinition("""
            UPDATE marketing_signups SET state = CASE WHEN state = 'Confirmed' THEN state ELSE 'Failed' END, last_error = left(@status, 1000)
            WHERE internet_message_id = ANY(@ids)
            """, new { ids = messageIds.ToArray(), status }, cancellationToken: ct)) > 0;
    }

    public async Task<int> PurgeAsync(int linkDays, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteAsync(new CommandDefinition("""
            DELETE FROM marketing_signups s
            WHERE s.created_utc < now() - make_interval(days => @linkDays)
              AND (s.state IN ('Queued','Sent','Failed')
                   OR (s.state = 'Confirmed' AND NOT EXISTS (SELECT 1 FROM marketing_subscribers p WHERE p.email = s.email)))
            """, new { linkDays }, cancellationToken: ct));
    }

    private async Task ExecAsync(string sql, object args, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(sql, args, cancellationToken: ct));
    }
}
