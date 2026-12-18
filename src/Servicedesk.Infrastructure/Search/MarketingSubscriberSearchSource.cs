using Dapper;
using Npgsql;
using Servicedesk.Domain.Search;
using Servicedesk.Infrastructure.Marketing;

namespace Servicedesk.Infrastructure.Search;

/// Global-search source for the marketing addresses (name, company, e-mail).
/// Only for agents and admins with the per-user Marketing flag, like the
/// API; re-checked in <see cref="SearchAsync"/> so a bypass of the façade
/// still yields zero hits without touching the database.
public sealed class MarketingSubscriberSearchSource : ISearchSource
{
    private readonly NpgsqlDataSource _dataSource;

    public MarketingSubscriberSearchSource(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public string Kind => SearchSourceKind.MarketingSubscribers;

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
            SearchSort.Newest => "s.created_utc DESC, s.id DESC",
            SearchSort.Oldest => "s.created_utc ASC, s.id ASC",
            _ => "rank DESC, s.email",
        };
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        var rows = (await conn.QueryAsync<Row>(new CommandDefinition($"""
            SELECT s.id AS Id, s.email::text AS Email, s.company_name AS CompanyName,
                   trim(s.first_name || ' ' || s.last_name) AS Name,
                   GREATEST(similarity(s.search_text, @query),
                            CASE WHEN s.search_text LIKE @pattern THEN 0.5 ELSE 0 END)::double precision AS Rank,
                   COUNT(*) OVER () AS TotalHits
            FROM marketing_subscribers s
            WHERE s.search_text % @query OR s.search_text LIKE @pattern
            ORDER BY {orderBy}
            LIMIT @limit OFFSET @offset
            """, new { query, pattern = MarketingSql.Contains(query), limit, offset }, cancellationToken: ct))).AsList();

        var hits = rows.Select(r => new SearchHit(
            Kind: Kind,
            EntityId: r.Id.ToString(),
            Title: r.Name.Length > 0 ? r.Name : r.Email,
            Snippet: string.Join(" · ", new[] { r.Name.Length > 0 ? r.Email : "", r.CompanyName }.Where(x => x.Length > 0)),
            Rank: r.Rank,
            Meta: new Dictionary<string, string?>())).ToList();
        var total = rows.Count > 0 ? (int)rows[0].TotalHits : 0;
        return new SearchGroup(Kind, hits, total, total > offset + hits.Count);
    }

    private sealed class Row
    {
        public Guid Id { get; set; }
        public string Email { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string CompanyName { get; set; } = string.Empty;
        public double Rank { get; set; }
        public long TotalHits { get; set; }
    }
}
