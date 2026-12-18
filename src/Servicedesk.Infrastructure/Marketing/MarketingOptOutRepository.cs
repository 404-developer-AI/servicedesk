using Dapper;
using Microsoft.AspNetCore.DataProtection;
using Npgsql;
using Servicedesk.Infrastructure.Security;

namespace Servicedesk.Infrastructure.Marketing;

/// Who must not be mailed, and the unsubscribe link. Everything is keyed on
/// the address, so a deleted and re-imported address stays unsubscribed.
public interface IMarketingOptOutRepository
{
    Task<(IReadOnlyList<MarketingExclusion> Items, int Total)> ListAsync(string? search, int page, int pageSize, CancellationToken ct);

    /// Adds one opt-out (null category = all marketing). False when it
    /// already existed or the category is not an unsubscribable one.
    Task<bool> AddOptOutAsync(string email, Guid? categoryId, string source, Guid? userId, CancellationToken ct);
    /// Admin correction: removes every opt-out of the address.
    Task<int> ClearOptOutsAsync(string email, CancellationToken ct);

    Task<bool> BlockAsync(string email, string note, Guid userId, CancellationToken ct);
    /// After an undeliverable mail. False when the address was blocked already.
    Task<bool> BlockBouncedAsync(string email, string note, CancellationToken ct);
    Task<bool> UnblockAsync(string email, CancellationToken ct);

    /// The raw token of the address's unsubscribe link (created on first use).
    Task<string> GetOrCreateTokenAsync(string email, CancellationToken ct);
    Task<bool> IsBlockedAsync(string email, CancellationToken ct);
    /// Null for an unknown or malformed token.
    Task<MarketingPreferences?> GetByTokenAsync(string? token, CancellationToken ct);
    /// Saves the recipient's choice. Only active Marketing categories can be
    /// changed; anything else in the request is ignored. Returns whether
    /// something changed, or null for an unknown token.
    Task<bool?> SaveByTokenAsync(string? token, bool optOutOfAll, IReadOnlyList<Guid> optOutCategoryIds, CancellationToken ct);
}

public sealed class MarketingOptOutRepository : IMarketingOptOutRepository
{
    public const string DataProtectionPurpose = "Servicedesk.Marketing.PreferenceToken.v1";

    private readonly NpgsqlDataSource _dataSource;
    private readonly LinkTokenCodec _codec;

    public MarketingOptOutRepository(NpgsqlDataSource dataSource, IDataProtectionProvider dataProtection)
    {
        _dataSource = dataSource;
        _codec = new LinkTokenCodec(dataProtection, DataProtectionPurpose);
    }

    public async Task<(IReadOnlyList<MarketingExclusion> Items, int Total)> ListAsync(string? search, int page, int pageSize, CancellationToken ct)
    {
        const string from = """
            FROM (
                SELECT x.email, max(x.changed) AS changed
                FROM (SELECT email, created_utc AS changed FROM marketing_opt_outs
                      UNION ALL SELECT email, created_utc FROM marketing_suppressions) x
                WHERE @search::text IS NULL OR lower(x.email::text) LIKE @search
                GROUP BY x.email) e
            """;
        var p = new
        {
            search = string.IsNullOrWhiteSpace(search) ? null : MarketingSql.Contains(search),
            limit = pageSize,
            offset = (page - 1) * pageSize,
        };
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        var total = await conn.ExecuteScalarAsync<int>(new CommandDefinition($"SELECT count(*)::int {from}", p, cancellationToken: ct));
        var items = await conn.QueryAsync<MarketingExclusion>(new CommandDefinition($"""
            SELECT e.email::text AS Email, e.changed AS LastChangeUtc,
                   EXISTS (SELECT 1 FROM marketing_opt_outs o WHERE o.email = e.email AND o.category_id IS NULL) AS OptedOutOfAll,
                   ARRAY(SELECT o.category_id FROM marketing_opt_outs o
                         WHERE o.email = e.email AND o.category_id IS NOT NULL) AS OptedOutCategoryIds,
                   b.reason AS BlockedReason, b.note AS BlockedNote,
                   EXISTS (SELECT 1 FROM marketing_subscribers s WHERE s.email = e.email) AS OnList
            {from}
            LEFT JOIN marketing_suppressions b ON b.email = e.email
            ORDER BY e.changed DESC, e.email LIMIT @limit OFFSET @offset
            """, p, cancellationToken: ct));
        return (items.AsList(), total);
    }

    public async Task<bool> AddOptOutAsync(string email, Guid? categoryId, string source, Guid? userId, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteAsync(new CommandDefinition("""
            INSERT INTO marketing_opt_outs (email, category_id, source, created_by_user_id)
            SELECT @email, @categoryId, @source, @userId
            WHERE @categoryId::uuid IS NULL
               OR EXISTS (SELECT 1 FROM marketing_categories c WHERE c.id = @categoryId AND c.kind = 'Marketing')
            ON CONFLICT DO NOTHING
            """, new { email, categoryId, source, userId }, cancellationToken: ct)) > 0;
    }

    public async Task<int> ClearOptOutsAsync(string email, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM marketing_opt_outs WHERE email = @email::citext", new { email }, cancellationToken: ct));
    }

    public Task<bool> BlockAsync(string email, string note, Guid userId, CancellationToken ct) => BlockAsync(email, "Manual", note, userId, ct);

    public Task<bool> BlockBouncedAsync(string email, string note, CancellationToken ct) => BlockAsync(email, "Bounced", note, null, ct);

    private async Task<bool> BlockAsync(string email, string reason, string note, Guid? userId, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteAsync(new CommandDefinition("""
            INSERT INTO marketing_suppressions (email, reason, note, created_by_user_id)
            VALUES (@email, @reason, @note, @userId) ON CONFLICT (email) DO NOTHING
            """, new { email, reason, note, userId }, cancellationToken: ct)) > 0;
    }

    public async Task<bool> UnblockAsync(string email, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM marketing_suppressions WHERE email = @email::citext", new { email }, cancellationToken: ct)) > 0;
    }

    public async Task<bool> IsBlockedAsync(string email, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteScalarAsync<bool>(new CommandDefinition(
            "SELECT EXISTS (SELECT 1 FROM marketing_suppressions WHERE email = @email::citext)", new { email }, cancellationToken: ct));
    }

    public async Task<string> GetOrCreateTokenAsync(string email, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        var (raw, hash, cipher) = _codec.Mint();
        // A no-op update so the existing row comes back when there is one.
        var stored = await conn.ExecuteScalarAsync<byte[]>(new CommandDefinition("""
            INSERT INTO marketing_preference_links (token_hash, token_cipher, email) VALUES (@hash, @cipher, @email)
            ON CONFLICT (email) DO UPDATE SET email = marketing_preference_links.email
            RETURNING token_cipher
            """, new { hash, cipher, email }, cancellationToken: ct));
        if (stored is not null && _codec.Reveal(stored) is { } existing) return existing;

        // The key ring was lost: the old token can't be read back, so the
        // address gets a new link (links in mails already sent stop working).
        await conn.ExecuteAsync(new CommandDefinition("""
            UPDATE marketing_preference_links SET token_hash = @hash, token_cipher = @cipher WHERE email = @email::citext
            """, new { hash, cipher, email }, cancellationToken: ct));
        return raw;
    }

    public async Task<MarketingPreferences?> GetByTokenAsync(string? token, CancellationToken ct)
    {
        if (LinkTokenCodec.HashForLookup(token) is not { } hash) return null;
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        var rows = (await conn.QueryAsync<(string Email, bool HasOptOut, Guid? CategoryId)>(new CommandDefinition("""
            SELECT l.email::text, o.id IS NOT NULL, o.category_id
            FROM marketing_preference_links l
            LEFT JOIN marketing_opt_outs o ON o.email = l.email
            WHERE l.token_hash = @hash
            """, new { hash }, cancellationToken: ct))).AsList();
        if (rows.Count == 0) return null;
        return new MarketingPreferences(
            rows[0].Email,
            rows.Any(r => r.HasOptOut && r.CategoryId is null),
            rows.Where(r => r.CategoryId is not null).Select(r => r.CategoryId!.Value).ToList());
    }

    public async Task<bool?> SaveByTokenAsync(string? token, bool optOutOfAll, IReadOnlyList<Guid> optOutCategoryIds, CancellationToken ct)
    {
        if (LinkTokenCodec.HashForLookup(token) is not { } hash) return null;
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var email = await conn.ExecuteScalarAsync<string?>(new CommandDefinition(
            "SELECT email::text FROM marketing_preference_links WHERE token_hash = @hash FOR UPDATE",
            new { hash }, tx, cancellationToken: ct));
        if (email is null) return null;

        var p = new { email, optOutOfAll, ids = optOutCategoryIds.ToArray() };
        // An opt-out of an inactive category is not on the page, so it stays.
        var removed = await conn.ExecuteAsync(new CommandDefinition("""
            DELETE FROM marketing_opt_outs o
            WHERE o.email = @email::citext
              AND ((o.category_id IS NULL AND NOT @optOutOfAll)
                   OR (NOT (o.category_id = ANY(@ids))
                       AND EXISTS (SELECT 1 FROM marketing_categories c
                                   WHERE c.id = o.category_id AND c.kind = 'Marketing' AND c.is_active)))
            """, p, tx, cancellationToken: ct));
        var added = await conn.ExecuteAsync(new CommandDefinition("""
            INSERT INTO marketing_opt_outs (email, category_id, source)
            SELECT @email::citext, NULL::uuid, 'Recipient' WHERE @optOutOfAll
            UNION ALL
            SELECT @email::citext, c.id, 'Recipient' FROM marketing_categories c
            WHERE c.id = ANY(@ids) AND c.kind = 'Marketing' AND c.is_active
            ON CONFLICT DO NOTHING
            """, p, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return removed + added > 0;
    }
}
