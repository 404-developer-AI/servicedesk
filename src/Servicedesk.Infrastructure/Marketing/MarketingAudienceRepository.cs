using Dapper;
using Npgsql;

namespace Servicedesk.Infrastructure.Marketing;

public enum MarketingWriteResult { Ok, NotFound, NameTaken, InUse, Conflict }

/// Tags, segments (saved tag rules) and mail categories, plus the count of
/// who an audience would reach per category.
public interface IMarketingAudienceRepository
{
    Task<IReadOnlyList<MarketingTag>> ListTagsAsync(CancellationToken ct);
    Task<(MarketingWriteResult Result, Guid Id)> CreateTagAsync(string name, CancellationToken ct);
    Task<MarketingWriteResult> RenameTagAsync(Guid id, string name, CancellationToken ct);
    /// InUse while a segment uses the tag.
    Task<MarketingWriteResult> DeleteTagAsync(Guid id, CancellationToken ct);

    Task<IReadOnlyList<MarketingSegment>> ListSegmentsAsync(CancellationToken ct);
    Task<MarketingTagRules?> GetSegmentRulesAsync(Guid id, CancellationToken ct);
    /// Creates (null id) or replaces a segment. NotFound also covers a tag
    /// that no longer exists: a rule is never dropped silently.
    Task<(MarketingWriteResult Result, Guid Id)> SaveSegmentAsync(Guid? id, string name, string description, MarketingTagRules rules, CancellationToken ct);
    Task<MarketingWriteResult> DeleteSegmentAsync(Guid id, CancellationToken ct);

    Task<IReadOnlyList<MarketingCategory>> ListCategoriesAsync(CancellationToken ct);
    Task<(MarketingWriteResult Result, Guid Id)> CreateCategoryAsync(string name, string description, string kind, CancellationToken ct);
    /// The kind is fixed at creation.
    Task<MarketingWriteResult> UpdateCategoryAsync(Guid id, string name, string description, bool isActive, CancellationToken ct);

    Task<MarketingReach> GetReachAsync(MarketingTagRules rules, CancellationToken ct);
}

public sealed class MarketingAudienceRepository : IMarketingAudienceRepository
{
    private readonly NpgsqlDataSource _dataSource;

    public MarketingAudienceRepository(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    // ---- tags ---------------------------------------------------------------

    public async Task<IReadOnlyList<MarketingTag>> ListTagsAsync(CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return (await conn.QueryAsync<MarketingTag>(new CommandDefinition("""
            SELECT t.id AS Id, t.name::text AS Name,
                   (SELECT count(*)::int FROM marketing_subscriber_tags st WHERE st.tag_id = t.id) AS AddressCount,
                   (SELECT count(*)::int FROM marketing_segment_tags gt WHERE gt.tag_id = t.id)    AS SegmentCount
            FROM marketing_tags t ORDER BY t.name
            """, cancellationToken: ct))).AsList();
    }

    public Task<(MarketingWriteResult Result, Guid Id)> CreateTagAsync(string name, CancellationToken ct)
        => InsertAsync("INSERT INTO marketing_tags (name) VALUES (@name) ON CONFLICT (name) DO NOTHING RETURNING id", new { name }, ct);

    public Task<MarketingWriteResult> RenameTagAsync(Guid id, string name, CancellationToken ct)
        => WriteAsync("UPDATE marketing_tags SET name = @name WHERE id = @id", new { id, name }, ct);

    public Task<MarketingWriteResult> DeleteTagAsync(Guid id, CancellationToken ct)
        => WriteAsync("DELETE FROM marketing_tags WHERE id = @id", new { id }, ct);

    // ---- segments -----------------------------------------------------------

    public async Task<IReadOnlyList<MarketingSegment>> ListSegmentsAsync(CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return (await conn.QueryAsync<SegmentRow>(new CommandDefinition($"""
            SELECT g.id AS Id, g.name::text AS Name, g.description AS Description,
                   r.any_tags AS AnyTagIds, r.all_tags AS AllTagIds, r.none_tags AS NoneTagIds,
                   (SELECT count(*)::int FROM marketing_subscribers s
                    WHERE {MarketingSql.MatchesTagRules("r.any_tags", "r.all_tags", "r.none_tags")}) AS AddressCount
            FROM marketing_segments g
            CROSS JOIN LATERAL (
                SELECT COALESCE(array_agg(gt.tag_id) FILTER (WHERE gt.mode = 'Any'),  ARRAY[]::uuid[]) AS any_tags,
                       COALESCE(array_agg(gt.tag_id) FILTER (WHERE gt.mode = 'All'),  ARRAY[]::uuid[]) AS all_tags,
                       COALESCE(array_agg(gt.tag_id) FILTER (WHERE gt.mode = 'None'), ARRAY[]::uuid[]) AS none_tags
                FROM marketing_segment_tags gt WHERE gt.segment_id = g.id) r
            ORDER BY g.name
            """, cancellationToken: ct)))
            .Select(r => new MarketingSegment(r.Id, r.Name, r.Description, r.AnyTagIds, r.AllTagIds, r.NoneTagIds, r.AddressCount))
            .ToList();
    }

    public async Task<MarketingTagRules?> GetSegmentRulesAsync(Guid id, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        var rows = (await conn.QueryAsync<(Guid? TagId, string? Mode)>(new CommandDefinition("""
            SELECT gt.tag_id, gt.mode FROM marketing_segments g
            LEFT JOIN marketing_segment_tags gt ON gt.segment_id = g.id
            WHERE g.id = @id
            """, new { id }, cancellationToken: ct))).AsList();
        if (rows.Count == 0) return null;
        Guid[] Of(string mode) => rows.Where(r => r.Mode == mode).Select(r => r.TagId!.Value).ToArray();
        return new MarketingTagRules(Of("Any"), Of("All"), Of("None"));
    }

    public async Task<(MarketingWriteResult Result, Guid Id)> SaveSegmentAsync(
        Guid? id, string name, string description, MarketingTagRules rules, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        try
        {
            var saved = id is null
                ? await conn.ExecuteScalarAsync<Guid?>(new CommandDefinition(
                    "INSERT INTO marketing_segments (name, description) VALUES (@name, @description) RETURNING id",
                    new { name, description }, tx, cancellationToken: ct))
                : await conn.ExecuteScalarAsync<Guid?>(new CommandDefinition(
                    "UPDATE marketing_segments SET name = @name, description = @description, updated_utc = now() WHERE id = @id RETURNING id",
                    new { id, name, description }, tx, cancellationToken: ct));
            if (saved is null) return (MarketingWriteResult.NotFound, Guid.Empty);

            // The foreign key refuses a tag that was deleted meanwhile.
            await conn.ExecuteAsync(new CommandDefinition("""
                DELETE FROM marketing_segment_tags WHERE segment_id = @saved;
                INSERT INTO marketing_segment_tags (segment_id, tag_id, mode)
                SELECT @saved, x, 'Any'  FROM unnest(@any)  AS x UNION ALL
                SELECT @saved, x, 'All'  FROM unnest(@all)  AS x UNION ALL
                SELECT @saved, x, 'None' FROM unnest(@none) AS x;
                """, new { saved, any = rules.Any, all = rules.All, none = rules.None }, tx, cancellationToken: ct));
            await tx.CommitAsync(ct);
            return (MarketingWriteResult.Ok, saved.Value);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return (MarketingWriteResult.NameTaken, Guid.Empty);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            return (MarketingWriteResult.NotFound, Guid.Empty);
        }
    }

    public Task<MarketingWriteResult> DeleteSegmentAsync(Guid id, CancellationToken ct)
        => WriteAsync("DELETE FROM marketing_segments WHERE id = @id", new { id }, ct);

    // ---- categories ---------------------------------------------------------

    public async Task<IReadOnlyList<MarketingCategory>> ListCategoriesAsync(CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return (await conn.QueryAsync<MarketingCategory>(new CommandDefinition("""
            SELECT id AS Id, name::text AS Name, description AS Description, kind AS Kind, is_active AS IsActive
            FROM marketing_categories ORDER BY is_active DESC, kind, name
            """, cancellationToken: ct))).AsList();
    }

    public Task<(MarketingWriteResult Result, Guid Id)> CreateCategoryAsync(string name, string description, string kind, CancellationToken ct)
        => InsertAsync("""
            INSERT INTO marketing_categories (name, description, kind) VALUES (@name, @description, @kind)
            ON CONFLICT (name) DO NOTHING RETURNING id
            """, new { name, description, kind }, ct);

    public Task<MarketingWriteResult> UpdateCategoryAsync(Guid id, string name, string description, bool isActive, CancellationToken ct)
        => WriteAsync("""
            UPDATE marketing_categories
            SET name = @name, description = @description, is_active = @isActive, updated_utc = now()
            WHERE id = @id
            """, new { id, name, description, isActive }, ct);

    // ---- reach --------------------------------------------------------------

    public async Task<MarketingReach> GetReachAsync(MarketingTagRules rules, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        var p = MarketingSql.RuleParameters(rules);
        var (total, blocked) = await conn.QuerySingleAsync<(int, int)>(new CommandDefinition($"""
            SELECT count(*)::int,
                   (count(*) FILTER (WHERE EXISTS (SELECT 1 FROM marketing_suppressions b WHERE b.email = s.email)))::int
            FROM marketing_subscribers s WHERE {MarketingSql.MatchesRules}
            """, p, cancellationToken: ct));
        var categories = await conn.QueryAsync<MarketingCategoryReach>(new CommandDefinition($"""
            SELECT c.id AS CategoryId, c.name::text AS Name, c.kind AS Kind,
                   (SELECT count(*)::int FROM marketing_subscribers s
                    WHERE {MarketingSql.MatchesRules} AND {MarketingSql.ReachableForCategory}) AS Reachable
            FROM marketing_categories c WHERE c.is_active ORDER BY c.kind, c.name
            """, p, cancellationToken: ct));
        return new MarketingReach(total, blocked, categories.AsList());
    }

    // ---- helpers ------------------------------------------------------------

    private async Task<(MarketingWriteResult, Guid)> InsertAsync(string sql, object parameters, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        var id = await conn.ExecuteScalarAsync<Guid?>(new CommandDefinition(sql, parameters, cancellationToken: ct));
        return id is null ? (MarketingWriteResult.NameTaken, Guid.Empty) : (MarketingWriteResult.Ok, id.Value);
    }

    private async Task<MarketingWriteResult> WriteAsync(string sql, object parameters, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        try
        {
            var rows = await conn.ExecuteAsync(new CommandDefinition(sql, parameters, cancellationToken: ct));
            return rows > 0 ? MarketingWriteResult.Ok : MarketingWriteResult.NotFound;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return MarketingWriteResult.NameTaken;
        }
        // ON DELETE RESTRICT raises restrict_violation (23001) from PostgreSQL 18 on.
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.RestrictViolation)
        {
            return MarketingWriteResult.InUse;
        }
    }

    private sealed class SegmentRow
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public Guid[] AnyTagIds { get; set; } = [];
        public Guid[] AllTagIds { get; set; } = [];
        public Guid[] NoneTagIds { get; set; } = [];
        public int AddressCount { get; set; }
    }
}
