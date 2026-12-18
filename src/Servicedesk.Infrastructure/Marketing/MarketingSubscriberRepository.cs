using Dapper;
using Npgsql;

namespace Servicedesk.Infrastructure.Marketing;

/// The marketing addresses. Separate from contacts and companies by design:
/// nothing here reads or writes those tables.
public interface IMarketingSubscriberRepository
{
    Task<(IReadOnlyList<MarketingSubscriber> Items, int Total)> ListAsync(MarketingSubscriberQuery query, CancellationToken ct);
    Task<MarketingSubscriber?> GetAsync(Guid id, CancellationToken ct);
    Task<MarketingSubscriber?> GetByEmailAsync(string email, CancellationToken ct);
    /// Null when the address is already on the list.
    Task<Guid?> CreateAsync(MarketingSubscriberInput input, Guid userId, CancellationToken ct);
    /// The address itself never changes: a new address is a new person, with
    /// its own opt-outs.
    Task<bool> UpdateAsync(Guid id, MarketingSubscriberInput input, CancellationToken ct);
    /// Removes the address; its opt-outs, block and unsubscribe link stay.
    Task<bool> DeleteAsync(Guid id, CancellationToken ct);
    /// Returns how many of the addresses exist.
    Task<int> ChangeTagsAsync(IReadOnlyList<Guid> ids, IReadOnlyList<Guid> add, IReadOnlyList<Guid> remove, CancellationToken ct);
}

public sealed class MarketingSubscriberRepository : IMarketingSubscriberRepository
{
    private const string Columns = """
        s.id AS Id, s.email::text AS Email, s.first_name AS FirstName, s.last_name AS LastName,
        s.company_name AS CompanyName, s.consent_basis AS ConsentBasis, s.consent_note AS ConsentNote,
        s.source AS Source, s.created_utc AS CreatedUtc, s.updated_utc AS UpdatedUtc,
        ARRAY(SELECT st.tag_id FROM marketing_subscriber_tags st
              JOIN marketing_tags t ON t.id = st.tag_id
              WHERE st.subscriber_id = s.id ORDER BY t.name) AS TagIds,
        EXISTS (SELECT 1 FROM marketing_opt_outs o WHERE o.email = s.email AND o.category_id IS NULL) AS OptedOutOfAll,
        ARRAY(SELECT o.category_id FROM marketing_opt_outs o
              WHERE o.email = s.email AND o.category_id IS NOT NULL) AS OptedOutCategoryIds,
        (SELECT b.reason FROM marketing_suppressions b WHERE b.email = s.email) AS BlockedReason
        """;

    private readonly NpgsqlDataSource _dataSource;

    public MarketingSubscriberRepository(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public async Task<(IReadOnlyList<MarketingSubscriber> Items, int Total)> ListAsync(MarketingSubscriberQuery query, CancellationToken ct)
    {
        // Fixed switch over the status — never user input.
        var status = query.Status switch
        {
            MarketingSubscriberStatuses.OptedOut => "AND EXISTS (SELECT 1 FROM marketing_opt_outs o WHERE o.email = s.email)",
            MarketingSubscriberStatuses.Blocked => "AND EXISTS (SELECT 1 FROM marketing_suppressions b WHERE b.email = s.email)",
            _ => "",
        };
        var search = string.IsNullOrWhiteSpace(query.Search) ? null : MarketingSql.Contains(query.Search);
        var where = $"""
            FROM marketing_subscribers s
            WHERE (@search::text IS NULL OR s.search_text LIKE @search)
              AND {MarketingSql.MatchesRules}
              {status}
            """;
        var p = MarketingSql.RuleParameters(query.Rules);
        p.Add("search", search);
        p.Add("limit", query.PageSize);
        p.Add("offset", (query.Page - 1) * query.PageSize);

        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        var total = await conn.ExecuteScalarAsync<int>(new CommandDefinition($"SELECT count(*)::int {where}", p, cancellationToken: ct));
        var items = await conn.QueryAsync<MarketingSubscriber>(new CommandDefinition(
            $"SELECT {Columns} {where} ORDER BY s.email LIMIT @limit OFFSET @offset", p, cancellationToken: ct));
        return (items.AsList(), total);
    }

    public async Task<MarketingSubscriber?> GetAsync(Guid id, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.QuerySingleOrDefaultAsync<MarketingSubscriber>(new CommandDefinition(
            $"SELECT {Columns} FROM marketing_subscribers s WHERE s.id = @id", new { id }, cancellationToken: ct));
    }

    public async Task<MarketingSubscriber?> GetByEmailAsync(string email, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.QuerySingleOrDefaultAsync<MarketingSubscriber>(new CommandDefinition(
            $"SELECT {Columns} FROM marketing_subscribers s WHERE s.email = @email::citext", new { email }, cancellationToken: ct));
    }

    public async Task<Guid?> CreateAsync(MarketingSubscriberInput input, Guid userId, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var id = await conn.ExecuteScalarAsync<Guid?>(new CommandDefinition("""
            INSERT INTO marketing_subscribers
                (email, first_name, last_name, company_name, consent_basis, consent_note, source, created_by_user_id)
            VALUES (@Email, @FirstName, @LastName, @CompanyName, @ConsentBasis, @ConsentNote, 'Manual', @userId)
            ON CONFLICT (email) DO NOTHING
            RETURNING id
            """, new
        {
            input.Email, input.FirstName, input.LastName, input.CompanyName, input.ConsentBasis, input.ConsentNote, userId,
        }, tx, cancellationToken: ct));
        if (id is null) return null;
        await ReplaceTagsAsync(conn, tx, id.Value, input.TagIds, ct);
        await tx.CommitAsync(ct);
        return id;
    }

    public async Task<bool> UpdateAsync(Guid id, MarketingSubscriberInput input, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var rows = await conn.ExecuteAsync(new CommandDefinition("""
            UPDATE marketing_subscribers
            SET first_name = @FirstName, last_name = @LastName, company_name = @CompanyName,
                consent_basis = @ConsentBasis, consent_note = @ConsentNote, updated_utc = now()
            WHERE id = @id
            """, new
        {
            id, input.FirstName, input.LastName, input.CompanyName, input.ConsentBasis, input.ConsentNote,
        }, tx, cancellationToken: ct));
        if (rows == 0) return false;
        await ReplaceTagsAsync(conn, tx, id, input.TagIds, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM marketing_subscribers WHERE id = @id", new { id }, cancellationToken: ct)) > 0;
    }

    public async Task<int> ChangeTagsAsync(IReadOnlyList<Guid> ids, IReadOnlyList<Guid> add, IReadOnlyList<Guid> remove, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var p = new { ids = ids.ToArray(), add = add.ToArray(), remove = remove.ToArray() };
        var found = await conn.ExecuteAsync(new CommandDefinition(
            "UPDATE marketing_subscribers SET updated_utc = now() WHERE id = ANY(@ids)", p, tx, cancellationToken: ct));
        await conn.ExecuteAsync(new CommandDefinition("""
            DELETE FROM marketing_subscriber_tags WHERE subscriber_id = ANY(@ids) AND tag_id = ANY(@remove);
            INSERT INTO marketing_subscriber_tags (subscriber_id, tag_id)
            SELECT s.id, t.id FROM marketing_subscribers s CROSS JOIN marketing_tags t
            WHERE s.id = ANY(@ids) AND t.id = ANY(@add)
            ON CONFLICT DO NOTHING;
            """, p, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return found;
    }

    private static Task ReplaceTagsAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Guid id, IReadOnlyList<Guid> tagIds, CancellationToken ct)
        => conn.ExecuteAsync(new CommandDefinition("""
            DELETE FROM marketing_subscriber_tags WHERE subscriber_id = @id AND NOT (tag_id = ANY(@tagIds));
            INSERT INTO marketing_subscriber_tags (subscriber_id, tag_id)
            SELECT @id, t.id FROM marketing_tags t WHERE t.id = ANY(@tagIds)
            ON CONFLICT DO NOTHING;
            """, new { id, tagIds = tagIds.ToArray() }, tx, cancellationToken: ct));
}
