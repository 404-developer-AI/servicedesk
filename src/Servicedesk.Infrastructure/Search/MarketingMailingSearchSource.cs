using Dapper;
using Npgsql;
using Servicedesk.Domain.Search;
using Servicedesk.Infrastructure.Marketing;

namespace Servicedesk.Infrastructure.Search;

/// Global-search source for the mailings (name, subject).
/// Same gate as the addresses: agents and admins with the Marketing flag,
/// re-checked in <see cref="SearchAsync"/>.
public sealed class MarketingMailingSearchSource : ISearchSource
{
    private readonly NpgsqlDataSource _dataSource;

    public MarketingMailingSearchSource(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public string Kind => SearchSourceKind.MarketingMailings;

    public bool IsAvailableFor(SearchPrincipal principal)
        => (principal.IsAdmin || principal.IsAgent) && principal.HasFeature(SearchFeature.Marketing);

    public async Task<SearchGroup> SearchAsync(SearchRequest request, SearchPrincipal principal, CancellationToken ct)
    {
        var query = request.Query.Trim().ToLowerInvariant();
        if (!IsAvailableFor(principal) || query.Length == 0)
            return new SearchGroup(Kind, Array.Empty<SearchHit>(), 0, false);

        var limit = Math.Clamp(request.Limit, 1, 100);
        var offset = Math.Max(0, request.Offset);

        // Fixed switch over SearchSort — never user input.
        var orderBy = request.Sort switch
        {
            SearchSort.Newest => "t.updated_utc DESC, t.id DESC",
            SearchSort.Oldest => "t.updated_utc ASC, t.id ASC",
            _ => "rank DESC, t.name",
        };
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        // Mailings are few: no index needed.
        var rows = (await conn.QueryAsync<Row>(new CommandDefinition($"""
            SELECT t.id AS Id, t.name AS Name, t.subject AS Subject,
                   GREATEST(similarity(lower(t.name), @query),
                            CASE WHEN lower(t.name || ' ' || t.subject) LIKE @pattern THEN 0.5 ELSE 0 END)::double precision AS Rank,
                   COUNT(*) OVER () AS TotalHits
            FROM marketing_mailings t
            WHERE lower(t.name) % @query OR lower(t.name || ' ' || t.subject) LIKE @pattern
            ORDER BY {orderBy}
            LIMIT @limit OFFSET @offset
            """, new { query, pattern = MarketingSql.Contains(query), limit, offset }, cancellationToken: ct))).AsList();

        var hits = rows.Select(r => new SearchHit(
            Kind: Kind,
            EntityId: r.Id.ToString(),
            Title: r.Name,
            Snippet: r.Subject,
            Rank: r.Rank,
            Meta: new Dictionary<string, string?>())).ToList();
        var total = rows.Count > 0 ? (int)rows[0].TotalHits : 0;
        return new SearchGroup(Kind, hits, total, total > offset + hits.Count);
    }

    private sealed class Row
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Subject { get; set; } = string.Empty;
        public double Rank { get; set; }
        public long TotalHits { get; set; }
    }
}
