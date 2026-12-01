using Dapper;
using Npgsql;
using static Servicedesk.Infrastructure.Insights.CustomerHours.CustomerHoursSql;

namespace Servicedesk.Infrastructure.Insights.CustomerHours;

/// v0.1.70 — Insights → Customer hours: logged ticket time per company.
///
/// Counted: <c>timesheet_entries</c> with a ticket, on a live (not deleted)
/// ticket, of a non-absence task, dated in the period. The company is the
/// ticket's <i>current</i> company; tickets without one form a "No company"
/// row. Time without a ticket (administration, meetings, absence) belongs to
/// no customer and is left out.
///
/// Deliberately <b>not</b> queue-scoped: the feature shows everyone's time
/// per customer, like the timesheet manager overview (user decision). The
/// per-user <c>customer_hours_enabled</c> flag is the access boundary.
public interface ICustomerHoursService
{
    Task<CustomerHoursSummary> GetSummaryAsync(
        CustomerHoursFilter filter, InsightsGranularity granularity, InsightsClock clock, CancellationToken ct = default);

    Task<CustomerHoursCompanyPage> ListCompaniesAsync(
        CustomerHoursFilter filter, string? search, CustomerHoursSort<CustomerHoursCompanySort> sort,
        int offset, int limit, CancellationToken ct = default);

    Task<CustomerHoursTicketPage> ListTicketsAsync(
        CustomerHoursFilter filter, string? search, CustomerHoursSort<CustomerHoursTicketSort> sort,
        int offset, int limit, CancellationToken ct = default);

    /// The entries behind the figures, newest first; <paramref name="ticketId"/>
    /// narrows to one ticket.
    Task<CustomerHoursEntryPage> ListEntriesAsync(
        CustomerHoursFilter filter, Guid? ticketId, int offset, int limit, CancellationToken ct = default);

    Task<CustomerHoursCompanyInfo?> GetCompanyAsync(Guid companyId, CancellationToken ct = default);
}

public sealed class CustomerHoursService : ICustomerHoursService
{
    private readonly NpgsqlDataSource _dataSource;

    public CustomerHoursService(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public async Task<CustomerHoursSummary> GetSummaryAsync(
        CustomerHoursFilter filter, InsightsGranularity granularity, InsightsClock clock, CancellationToken ct = default)
    {
        var buckets = InsightsCalendar.BuildBuckets(filter.Range, granularity);
        var cte = EntriesCte(filter);
        // Entries carry a local calendar date, so they bucket on the bucket's
        // first day (timestamp without zone), not on a UTC instant.
        var sql = $"""
            SELECT tk.id AS Id, tk.name AS Name, tk.archived AS Archived,
                   (ROW_NUMBER() OVER (ORDER BY tk.archived, tk.sort_order, lower(tk.name), tk.id) - 1)::int AS Slot
              FROM timesheet_tasks tk
             WHERE tk.is_absence = FALSE
             ORDER BY Slot;

            {cte}
            SELECT COALESCE(SUM(e.minutes), 0)::int AS Minutes,
                   COALESCE(SUM(e.minutes) FILTER (WHERE NOT e.invoiced), 0)::int AS UninvoicedMinutes,
                   COUNT(DISTINCT e.company_id)::int AS Companies,
                   COUNT(DISTINCT e.ticket_id)::int AS Tickets,
                   COUNT(DISTINCT e.user_id)::int AS Agents,
                   COALESCE(SUM(e.minutes) FILTER (WHERE e.company_id IS NULL), 0)::int AS NoCompanyMinutes
              FROM e;

            {cte}
            SELECT e.task_id AS TaskId,
                   width_bucket(e.entry_date::timestamp, @DateBounds) AS Bucket,
                   SUM(e.minutes)::int AS Minutes
              FROM e
             GROUP BY 1, 2;

            {cte}
            SELECT e.user_id AS Id,
                   COALESCE(NULLIF(TRIM(u.display_name), ''), u.email::text) AS Name,
                   SUM(e.minutes)::int AS Minutes
              FROM e
              JOIN users u ON u.id = e.user_id
             GROUP BY 1, 2
             ORDER BY 3 DESC, 2;

            {cte}
            SELECT e.company_id AS Id, co.name AS Name, SUM(e.minutes)::int AS Minutes
              FROM e
              JOIN companies co ON co.id = e.company_id
             GROUP BY 1, 2
             ORDER BY 3 DESC, 2
             LIMIT 1;
            """;

        var p = Parameters(filter);
        p.Add("DateBounds", buckets.Select(b => ToDbDate(b.From)).ToArray());

        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        await using var multi = await connection.QueryMultipleAsync(new CommandDefinition(sql, p, cancellationToken: ct));
        var tasks = (await multi.ReadAsync<TaskRow>())
            .Select(r => new CustomerHoursTask(r.Id, r.Name, r.Archived, r.Slot)).ToList();
        var totals = await multi.ReadSingleAsync<TotalsRow>();
        var cells = (await multi.ReadAsync<CellRow>()).ToList();
        var agents = (await multi.ReadAsync<AgentRow>())
            .Select(r => new CustomerHoursAgent(r.Id, r.Name, r.Minutes)).ToList();
        var top = (await multi.ReadAsync<AgentRow>()).FirstOrDefault();

        var (taskMinutes, bucketRows) = Assemble(tasks, buckets, cells);
        return new CustomerHoursSummary(
            filter.Range, granularity, clock.TimeZone.Id, clock.Today, tasks, taskMinutes,
            new CustomerHoursTotals(totals.Minutes, totals.UninvoicedMinutes, totals.Companies,
                totals.Tickets, totals.Agents, totals.NoCompanyMinutes),
            bucketRows, agents,
            top is null ? null : new CustomerHoursCompanyRef(top.Id, top.Name, top.Minutes));
    }

    /// Folds the (task, bucket) cells into per-task totals and the chart grid.
    /// Pure — unit-tested. Minutes are additive, so a task's total is the sum
    /// of its buckets.
    internal static (IReadOnlyList<int> TaskMinutes, IReadOnlyList<CustomerHoursBucket> Buckets) Assemble(
        IReadOnlyList<CustomerHoursTask> tasks, IReadOnlyList<InsightsBucket> buckets, IEnumerable<CellRow> cells)
    {
        var index = tasks.Select((t, i) => (t.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var totals = new int[tasks.Count];
        var grid = buckets.Select(_ => new int[tasks.Count]).ToArray();
        foreach (var c in cells)
        {
            if (!index.TryGetValue(c.TaskId, out var ti) || buckets.Count == 0) continue;
            // Entries outside 1..n cannot occur inside the window; clamp anyway.
            var bi = Math.Clamp((c.Bucket ?? 1) - 1, 0, buckets.Count - 1);
            grid[bi][ti] += c.Minutes;
            totals[ti] += c.Minutes;
        }
        return (totals, buckets.Select((b, i) => new CustomerHoursBucket(b.Start, b.From, b.To, grid[i])).ToList());
    }

    public async Task<CustomerHoursCompanyPage> ListCompaniesAsync(
        CustomerHoursFilter filter, string? search, CustomerHoursSort<CustomerHoursCompanySort> sort,
        int offset, int limit, CancellationToken ct = default)
    {
        var like = LikePattern(search);
        var cte = EntriesCte(filter);
        var rows = $"""
            {cte},
            c AS (
                SELECT e.company_id,
                       SUM(e.minutes)::int AS minutes,
                       COALESCE(SUM(e.minutes) FILTER (WHERE NOT e.invoiced), 0)::int AS uninvoiced,
                       COUNT(DISTINCT e.ticket_id)::int AS tickets,
                       COUNT(DISTINCT e.user_id)::int AS agents,
                       MAX(e.entry_date) AS last_date,
                       COALESCE(SUM(e.minutes) FILTER (WHERE e.task_id = @SortTaskId), 0)::int AS sort_task
                  FROM e
                 GROUP BY e.company_id
            ),
            r AS (
                SELECT c.*, co.name, co.code::text AS code, COALESCE(co.is_active, TRUE) AS is_active
                  FROM c
                  LEFT JOIN companies co ON co.id = c.company_id
                 {(like is null ? "" : "WHERE (co.name ILIKE @Like OR co.code ILIKE @Like)")}
            )
            """;
        var sql = $"""
            {rows}
            SELECT COUNT(*)::int FROM r;

            {rows},
            pg AS (
                SELECT r.* FROM r
                 ORDER BY {CompanyOrderBy(sort, "r")}
                 LIMIT @Limit OFFSET @Offset
            ),
            -- Per-task minutes per company in one grouped pass (the CSV pages
            -- every company); the null company keys on the zero UUID.
            tm AS (
                SELECT x.k, jsonb_object_agg(x.task_id, x.m)::text AS tasks
                  FROM (SELECT COALESCE(e.company_id, '00000000-0000-0000-0000-000000000000'::uuid) AS k,
                               e.task_id, SUM(e.minutes)::int AS m
                          FROM e
                         GROUP BY 1, 2) x
                 GROUP BY x.k
            )
            SELECT pg.company_id AS Id, pg.name AS Name, pg.code AS Code, pg.is_active AS IsActive,
                   pg.minutes AS Minutes, pg.uninvoiced AS UninvoicedMinutes,
                   pg.tickets AS Tickets, pg.agents AS Agents, pg.last_date AS LastDate,
                   tm.tasks AS Tasks
              FROM pg
              LEFT JOIN tm ON tm.k = COALESCE(pg.company_id, '00000000-0000-0000-0000-000000000000'::uuid)
             ORDER BY {CompanyOrderBy(sort, "pg")};
            """;

        var p = Parameters(filter);
        p.Add("Like", like);
        p.Add("SortTaskId", sort.TaskId);
        p.Add("Limit", limit);
        p.Add("Offset", offset);

        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        await using var multi = await connection.QueryMultipleAsync(new CommandDefinition(sql, p, cancellationToken: ct));
        var total = await multi.ReadSingleAsync<int>();
        var items = (await multi.ReadAsync<CompanyListRow>())
            .Select(r => new CustomerHoursCompanyRow(
                r.Id, r.Name, r.Code, r.IsActive, r.Minutes, r.UninvoicedMinutes, r.Tickets, r.Agents,
                FromDbDate(r.LastDate), ParseTaskMinutes(r.Tasks)))
            .ToList();
        return new CustomerHoursCompanyPage(total, items);
    }

    public async Task<CustomerHoursTicketPage> ListTicketsAsync(
        CustomerHoursFilter filter, string? search, CustomerHoursSort<CustomerHoursTicketSort> sort,
        int offset, int limit, CancellationToken ct = default)
    {
        var like = LikePattern(search);
        var cte = EntriesCte(filter);
        var rows = $"""
            {cte},
            k AS (
                SELECT e.ticket_id,
                       SUM(e.minutes)::int AS minutes,
                       COALESCE(SUM(e.minutes) FILTER (WHERE NOT e.invoiced), 0)::int AS uninvoiced,
                       MAX(e.entry_date) AS last_date
                  FROM e
                 GROUP BY e.ticket_id
            ),
            p AS (
                SELECT k.*, t.number, t.subject, t.company_id, t.status_id,
                       (SELECT COALESCE(SUM(a.minutes), 0)::int
                          FROM timesheet_entries a
                          JOIN timesheet_tasks ak ON ak.id = a.task_id
                         WHERE a.ticket_id = k.ticket_id AND ak.is_absence = FALSE) AS all_time
                  FROM k
                  JOIN tickets t ON t.id = k.ticket_id
                 {(like is null ? "" : "WHERE (t.subject ILIKE @Like OR t.number::text LIKE @Like)")}
            )
            """;
        var sql = $"""
            {rows}
            SELECT COUNT(*)::int FROM p;

            {rows},
            pg AS (
                SELECT p.* FROM p
                 ORDER BY {TicketOrderBy(sort, "p")}
                 LIMIT @Limit OFFSET @Offset
            )
            SELECT pg.ticket_id AS Id, pg.number AS Number, pg.subject AS Subject,
                   pg.company_id AS CompanyId, co.name AS CompanyName,
                   s.name AS StatusName, s.color AS StatusColor, s.state_category AS StatusCategory,
                   pg.minutes AS Minutes, pg.uninvoiced AS UninvoicedMinutes, pg.all_time AS AllTimeMinutes,
                   pg.last_date AS LastDate,
                   ARRAY(SELECT DISTINCT COALESCE(NULLIF(TRIM(u.display_name), ''), u.email::text)
                           FROM e JOIN users u ON u.id = e.user_id
                          WHERE e.ticket_id = pg.ticket_id
                          ORDER BY 1) AS Agents,
                   (SELECT jsonb_object_agg(x.task_id, x.m)::text
                      FROM (SELECT e.task_id, SUM(e.minutes)::int AS m
                              FROM e WHERE e.ticket_id = pg.ticket_id
                             GROUP BY e.task_id) x) AS Tasks
              FROM pg
              JOIN statuses s ON s.id = pg.status_id
              LEFT JOIN companies co ON co.id = pg.company_id
             ORDER BY {TicketOrderBy(sort, "pg")};
            """;

        var p = Parameters(filter);
        p.Add("Like", like);
        p.Add("Limit", limit);
        p.Add("Offset", offset);

        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        await using var multi = await connection.QueryMultipleAsync(new CommandDefinition(sql, p, cancellationToken: ct));
        var total = await multi.ReadSingleAsync<int>();
        var items = (await multi.ReadAsync<TicketListRow>())
            .Select(r => new CustomerHoursTicketRow(
                r.Id, r.Number, r.Subject, r.CompanyId, r.CompanyName, r.StatusName, r.StatusColor, r.StatusCategory,
                r.Minutes, r.UninvoicedMinutes, r.AllTimeMinutes, FromDbDate(r.LastDate),
                r.Agents ?? Array.Empty<string>(), ParseTaskMinutes(r.Tasks)))
            .ToList();
        return new CustomerHoursTicketPage(total, items);
    }

    public async Task<CustomerHoursEntryPage> ListEntriesAsync(
        CustomerHoursFilter filter, Guid? ticketId, int offset, int limit, CancellationToken ct = default)
    {
        var cte = EntriesCte(filter, oneTicket: ticketId is not null);
        var sql = $"""
            {cte}
            SELECT COUNT(*)::int FROM e;

            {cte}
            SELECT e.id AS Id, e.entry_date AS EntryDate, e.start_minutes AS StartMinutes,
                   e.end_minutes AS EndMinutes, e.minutes AS Minutes,
                   COALESCE(NULLIF(TRIM(u.display_name), ''), u.email::text) AS AgentName,
                   tk.name AS TaskName, e.description AS Description, e.invoiced AS Invoiced,
                   t.id AS TicketId, t.number AS TicketNumber, t.subject AS TicketSubject,
                   co.name AS CompanyName, co.code::text AS CompanyCode
              FROM e
              JOIN tickets t ON t.id = e.ticket_id
              JOIN users u ON u.id = e.user_id
              JOIN timesheet_tasks tk ON tk.id = e.task_id
              LEFT JOIN companies co ON co.id = e.company_id
             ORDER BY e.entry_date DESC, e.start_minutes DESC, e.id
             LIMIT @Limit OFFSET @Offset;
            """;

        var p = Parameters(filter);
        p.Add("TicketId", ticketId);
        p.Add("Limit", limit);
        p.Add("Offset", offset);

        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        await using var multi = await connection.QueryMultipleAsync(new CommandDefinition(sql, p, cancellationToken: ct));
        var total = await multi.ReadSingleAsync<int>();
        var items = (await multi.ReadAsync<EntryRow>())
            .Select(r => new CustomerHoursEntry(
                r.Id, FromDbDate(r.EntryDate), r.StartMinutes, r.EndMinutes, r.Minutes, r.AgentName, r.TaskName,
                r.Description, r.Invoiced, r.TicketId, r.TicketNumber, r.TicketSubject, r.CompanyName, r.CompanyCode))
            .ToList();
        return new CustomerHoursEntryPage(total, items);
    }

    public async Task<CustomerHoursCompanyInfo?> GetCompanyAsync(Guid companyId, CancellationToken ct = default)
    {
        const string sql = """
            SELECT id AS Id, name AS Name, code::text AS Code, is_active AS IsActive
              FROM companies WHERE id = @Id
            """;
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        var row = await connection.QuerySingleOrDefaultAsync<CompanyInfoRow>(
            new CommandDefinition(sql, new { Id = companyId }, cancellationToken: ct));
        return row is null ? null : new CustomerHoursCompanyInfo(row.Id, row.Name, row.Code, row.IsActive);
    }

    // ---- Dapper rows -------------------------------------------------------

    private sealed class TaskRow
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
        public bool Archived { get; set; }
        public int Slot { get; set; }
    }

    private sealed class TotalsRow
    {
        public int Minutes { get; set; }
        public int UninvoicedMinutes { get; set; }
        public int Companies { get; set; }
        public int Tickets { get; set; }
        public int Agents { get; set; }
        public int NoCompanyMinutes { get; set; }
    }

    internal sealed class CellRow
    {
        public Guid TaskId { get; set; }
        public int? Bucket { get; set; }
        public int Minutes { get; set; }
    }

    private sealed class AgentRow
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
        public int Minutes { get; set; }
    }

    private sealed class CompanyListRow
    {
        public Guid? Id { get; set; }
        public string? Name { get; set; }
        public string? Code { get; set; }
        public bool IsActive { get; set; }
        public int Minutes { get; set; }
        public int UninvoicedMinutes { get; set; }
        public int Tickets { get; set; }
        public int Agents { get; set; }
        public DateTime LastDate { get; set; }
        public string? Tasks { get; set; }
    }

    private sealed class TicketListRow
    {
        public Guid Id { get; set; }
        public long Number { get; set; }
        public string Subject { get; set; } = "";
        public Guid? CompanyId { get; set; }
        public string? CompanyName { get; set; }
        public string StatusName { get; set; } = "";
        public string StatusColor { get; set; } = "";
        public string StatusCategory { get; set; } = "";
        public int Minutes { get; set; }
        public int UninvoicedMinutes { get; set; }
        public int AllTimeMinutes { get; set; }
        public DateTime LastDate { get; set; }
        public string[]? Agents { get; set; }
        public string? Tasks { get; set; }
    }

    private sealed class EntryRow
    {
        public Guid Id { get; set; }
        public DateTime EntryDate { get; set; }
        public int StartMinutes { get; set; }
        public int EndMinutes { get; set; }
        public int Minutes { get; set; }
        public string AgentName { get; set; } = "";
        public string TaskName { get; set; } = "";
        public string Description { get; set; } = "";
        public bool Invoiced { get; set; }
        public Guid TicketId { get; set; }
        public long TicketNumber { get; set; }
        public string TicketSubject { get; set; } = "";
        public string? CompanyName { get; set; }
        public string? CompanyCode { get; set; }
    }

    private sealed class CompanyInfoRow
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
        public string Code { get; set; } = "";
        public bool IsActive { get; set; }
    }
}
