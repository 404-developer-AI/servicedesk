using Dapper;
using Npgsql;
using Servicedesk.Domain.Search;

namespace Servicedesk.Infrastructure.Search;

/// Global-search source for Calendar schedules: templates by name or
/// description and planned weeks by name. A hit routes to /schedules with
/// that template or week opened (meta <c>type</c> = template | week).
/// Available only to agents and admins with the per-user Calendar schedules
/// flag (admins included, same as the API); templates and weeks are shared
/// among flag holders. Re-checked inside <see cref="SearchAsync"/> so a
/// bypass of the façade still yields zero hits without touching the database.
public sealed class CalendarScheduleSearchSource : ISearchSource
{
    private readonly NpgsqlDataSource _dataSource;

    public CalendarScheduleSearchSource(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public string Kind => SearchSourceKind.CalendarSchedules;

    public bool IsAvailableFor(SearchPrincipal principal)
        => (principal.IsAdmin || principal.IsAgent) && principal.HasFeature(SearchFeature.CalendarSchedules);

    public async Task<SearchGroup> SearchAsync(SearchRequest request, SearchPrincipal principal, CancellationToken ct)
    {
        if (!IsAvailableFor(principal))
            return new SearchGroup(Kind, Array.Empty<SearchHit>(), 0, false);

        var normalized = request.Query.Trim().ToLowerInvariant();
        if (normalized.Length == 0)
            return new SearchGroup(Kind, Array.Empty<SearchHit>(), 0, false);

        var limit = Math.Clamp(request.Limit, 1, 100);
        var offset = Math.Max(0, request.Offset);

        // Fixed switch over SearchSort — never user input.
        var orderBy = request.Sort switch
        {
            SearchSort.Newest => "x.updated_utc DESC, x.id DESC",
            SearchSort.Oldest => "x.updated_utc ASC, x.id ASC",
            _ => "x.rank DESC, x.updated_utc DESC, x.id DESC",
        };

        var sql = $"""
            WITH q AS (SELECT lower(@query) AS norm,
                              '%' || replace(replace(replace(lower(@query), '\', '\\'), '%', '\%'), '_', '\_') || '%' AS pat),
            hits AS (
                SELECT t.id, 'template' AS type, t.name, NULL::date AS week_start, t.is_archived, t.updated_utc,
                       GREATEST(similarity(t.search_text, (SELECT norm FROM q)),
                                CASE WHEN t.search_text LIKE (SELECT pat FROM q) THEN 0.5 ELSE 0 END)::double precision AS rank
                FROM calendar_schedule_templates t
                WHERE t.search_text % (SELECT norm FROM q) OR t.search_text LIKE (SELECT pat FROM q)
                UNION ALL
                SELECT w.id, 'week', w.name, w.week_start, FALSE, w.updated_utc,
                       GREATEST(similarity(w.search_text, (SELECT norm FROM q)),
                                CASE WHEN w.search_text LIKE (SELECT pat FROM q) THEN 0.5 ELSE 0 END)::double precision
                FROM calendar_schedule_weeks w
                WHERE w.search_text % (SELECT norm FROM q) OR w.search_text LIKE (SELECT pat FROM q)
            )
            SELECT x.id AS Id, x.type AS Type, x.name AS Name, x.week_start AS WeekStart, x.is_archived AS IsArchived,
                   x.rank AS Rank, COUNT(*) OVER () AS TotalHits
            FROM hits x
            ORDER BY {orderBy}
            LIMIT @limit OFFSET @offset
            """;

        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        var rows = (await conn.QueryAsync<Row>(new CommandDefinition(sql, new
        {
            query = normalized,
            limit,
            offset,
        }, cancellationToken: ct))).ToList();

        var hits = rows.Select(r => new SearchHit(
            Kind: Kind,
            EntityId: r.Id.ToString(),
            Title: r.Name,
            Snippet: r.Type == "week"
                ? $"Planned week of {r.WeekStart:yyyy-MM-dd}"
                : r.IsArchived ? "Template · archived" : "Template",
            Rank: r.Rank,
            Meta: new Dictionary<string, string?>
            {
                ["type"] = r.Type,
                ["weekStart"] = r.WeekStart?.ToString("yyyy-MM-dd"),
            })).ToList();

        var total = rows.Count > 0 ? (int)rows[0].TotalHits : 0;
        return new SearchGroup(Kind, hits, total, total > offset + hits.Count);
    }

    private sealed class Row
    {
        public Guid Id { get; set; }
        public string Type { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public DateOnly? WeekStart { get; set; }
        public bool IsArchived { get; set; }
        public double Rank { get; set; }
        public long TotalHits { get; set; }
    }
}
