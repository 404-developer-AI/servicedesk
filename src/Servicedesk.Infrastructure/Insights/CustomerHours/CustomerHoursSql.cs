using System.Text;
using System.Text.Json;
using Dapper;
using Servicedesk.Infrastructure.Persistence.Tickets;

namespace Servicedesk.Infrastructure.Insights.CustomerHours;

/// SQL building blocks of <see cref="CustomerHoursService"/>. Every fragment
/// is a compile-time constant picked from the filter's shape; every value is
/// a bound parameter.
internal static class CustomerHoursSql
{
    /// The entries behind every figure: ticket-bound time on a live ticket,
    /// absence tasks excluded, dated in the period. Driven by
    /// ix_timesheet_entries_date_user; tickets and tasks join by primary key.
    /// The ticket's company is its current company (user decision).
    private const string BaseEntries = """
        SELECT te.id, te.minutes, te.task_id, te.invoiced, te.user_id, te.ticket_id,
               te.entry_date, te.start_minutes, te.end_minutes, te.description, t.company_id
          FROM timesheet_entries te
          JOIN tickets t ON t.id = te.ticket_id
          JOIN timesheet_tasks tk ON tk.id = te.task_id
         WHERE te.entry_date >= @FromDate AND te.entry_date <= @ToDate
           AND t.is_deleted = FALSE
           AND tk.is_absence = FALSE
        """;

    /// "WITH e AS (…)" for the filter, optionally narrowed to one ticket.
    internal static string EntriesCte(CustomerHoursFilter f, bool oneTicket = false)
    {
        var sb = new StringBuilder("WITH e AS (\n").Append(BaseEntries);
        if (f.TaskIds.Count > 0) sb.Append("\n           AND te.task_id = ANY(@TaskIds)");
        if (f.AgentId is not null) sb.Append("\n           AND te.user_id = @AgentId");
        if (f.Company is { } c)
            sb.Append(c.CompanyId is null ? "\n           AND t.company_id IS NULL" : "\n           AND t.company_id = @CompanyId");
        if (oneTicket) sb.Append("\n           AND te.ticket_id = @TicketId");
        return sb.Append("\n)").ToString();
    }

    internal static DynamicParameters Parameters(CustomerHoursFilter f)
    {
        var p = new DynamicParameters();
        p.Add("FromDate", ToDbDate(f.Range.From));
        p.Add("ToDate", ToDbDate(f.Range.To));
        p.Add("TaskIds", f.TaskIds.Distinct().ToArray());
        p.Add("AgentId", f.AgentId);
        p.Add("CompanyId", f.Company?.CompanyId);
        return p;
    }

    /// Dapper has no DateOnly handler: dates travel as unspecified DateTime.
    internal static DateTime ToDbDate(DateOnly d) => d.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);

    internal static DateOnly FromDbDate(DateTime d) => DateOnly.FromDateTime(d);

    /// A typed search as a contains-pattern (LIKE metacharacters literal).
    internal static string? LikePattern(string? q) =>
        string.IsNullOrWhiteSpace(q) ? null : "%" + TicketColumnSearch.EscapeLike(q.Trim()) + "%";

    internal static IReadOnlyDictionary<Guid, int> ParseTaskMinutes(string? json)
    {
        if (string.IsNullOrEmpty(json)) return new Dictionary<Guid, int>();
        return JsonSerializer.Deserialize<Dictionary<Guid, int>>(json) ?? new Dictionary<Guid, int>();
    }

    /// <paramref name="a"/> is the alias of the row source (a fixed literal).
    internal static string CompanyOrderBy(CustomerHoursSort<CustomerHoursCompanySort> sort, string a)
    {
        var dir = sort.Descending ? "DESC" : "ASC";
        var key = sort.Key switch
        {
            CustomerHoursCompanySort.Name => $"{a}.name {dir} NULLS LAST",
            CustomerHoursCompanySort.Uninvoiced => $"{a}.uninvoiced {dir}",
            CustomerHoursCompanySort.Tickets => $"{a}.tickets {dir}",
            CustomerHoursCompanySort.Agents => $"{a}.agents {dir}",
            CustomerHoursCompanySort.Last => $"{a}.last_date {dir}",
            CustomerHoursCompanySort.Task => $"{a}.sort_task {dir}",
            _ => $"{a}.minutes {dir}",
        };
        return key + $", {a}.name ASC NULLS LAST, {a}.company_id";
    }

    internal static string TicketOrderBy(CustomerHoursSort<CustomerHoursTicketSort> sort, string a)
    {
        var dir = sort.Descending ? "DESC" : "ASC";
        var key = sort.Key switch
        {
            CustomerHoursTicketSort.Total => $"{a}.minutes {dir}",
            CustomerHoursTicketSort.Uninvoiced => $"{a}.uninvoiced {dir}",
            CustomerHoursTicketSort.AllTime => $"{a}.all_time {dir}",
            CustomerHoursTicketSort.Number => $"{a}.number {dir}",
            _ => $"{a}.last_date {dir}",
        };
        return key + $", {a}.number DESC";
    }
}
