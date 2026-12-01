using Microsoft.AspNetCore.Mvc;
using Servicedesk.Api.Auth;
using Servicedesk.Infrastructure.Audit;
using Servicedesk.Infrastructure.Auth;
using Servicedesk.Infrastructure.Insights;
using Servicedesk.Infrastructure.Insights.CustomerHours;

namespace Servicedesk.Api.Insights;

/// v0.1.70 — Insights → Customer hours under <c>/api/insights/customer-hours</c>.
/// Agent/Admin at the group policy, then two per-user flags: the Insights
/// flag (in-handler, like every Insights call) and <c>customer_hours_enabled</c>
/// (<see cref="FeatureFlagFilter"/>), the real boundary for this data.
/// Deliberately not queue-scoped — see <see cref="ICustomerHoursService"/>.
///
/// Every call takes the Insights period (<c>period/offset/from/to/granularity</c>)
/// plus optional <c>taskIds</c>, <c>agentId</c> and <c>company</c>
/// (a company id, or <c>none</c> for tickets without a company).
public static class CustomerHoursEndpoints
{
    private const string ExportedEvent = "insights.customer_hours.exported";
    private const int DefaultPageSize = 25;
    private const int MaxPageSize = 200;
    private const int MaxTaskFilter = 100;

    /// Rows in one CSV — a guard against a runaway download, not a tunable.
    internal const int CsvRowCap = 50_000;

    public static RouteGroupBuilder MapCustomerHoursEndpoints(this RouteGroupBuilder insights)
    {
        var group = insights.MapGroup("/customer-hours").RequireFeature(UserFeature.CustomerHours);
        group.MapGet("", GetSummary).WithName("InsightsCustomerHours");
        group.MapGet("/companies", ListCompanies).WithName("InsightsCustomerHoursCompanies");
        group.MapGet("/tickets", ListTickets).WithName("InsightsCustomerHoursTickets");
        group.MapGet("/entries", ListEntries).WithName("InsightsCustomerHoursEntries");
        group.MapGet("/export.csv", ExportCsv).WithName("InsightsCustomerHoursExport");
        return insights;
    }

    public sealed record CustomerHoursQuery(
        [FromQuery] string? Period,
        [FromQuery] int? Offset,
        [FromQuery] string? From,
        [FromQuery] string? To,
        [FromQuery] string? Granularity,
        [FromQuery] Guid[]? TaskIds,
        [FromQuery] Guid? AgentId,
        [FromQuery] string? Company);

    private sealed record Resolved(
        CustomerHoursFilter Filter, InsightsGranularity Granularity, InsightsClock Clock, CustomerHoursCompanyInfo? Company);

    private static async Task<IResult> GetSummary(
        [AsParameters] CustomerHoursQuery query,
        HttpContext http, IUserService users, IInsightsService insights, ICustomerHoursService hours,
        CancellationToken ct)
    {
        var (r, deny) = await ResolveAsync(query, http, users, insights, hours, ct);
        if (deny is not null) return deny;

        var s = await hours.GetSummaryAsync(r!.Filter, r.Granularity, r.Clock, ct);
        return Results.Ok(new
        {
            from = s.Range.From,
            to = s.Range.To,
            granularity = s.Granularity.ToString().ToLowerInvariant(),
            timeZone = s.TimeZoneId,
            today = s.Today,
            company = CompanyDto(r.Filter.Company, r.Company),
            tasks = s.Tasks.Select(t => new { id = t.Id, name = t.Name, archived = t.Archived, slot = t.Slot }),
            taskMinutes = s.TaskMinutes,
            totals = new
            {
                minutes = s.Totals.Minutes,
                uninvoicedMinutes = s.Totals.UninvoicedMinutes,
                companies = s.Totals.Companies,
                tickets = s.Totals.Tickets,
                agents = s.Totals.Agents,
                noCompanyMinutes = s.Totals.NoCompanyMinutes,
            },
            buckets = s.Buckets.Select(b => new { start = b.Start, from = b.From, to = b.To, minutes = b.Minutes }),
            agents = s.Agents.Select(a => new { id = a.Id, name = a.Name, minutes = a.Minutes }),
            topCompany = s.TopCompany is { } top ? new { id = top.Id, name = top.Name, minutes = top.Minutes } : null,
        });
    }

    private static async Task<IResult> ListCompanies(
        [AsParameters] CustomerHoursQuery query,
        [FromQuery(Name = "q")] string? search,
        [FromQuery(Name = "sort")] string? sort,
        [FromQuery(Name = "dir")] string? dir,
        [FromQuery(Name = "listOffset")] int? listOffset,
        [FromQuery(Name = "limit")] int? limit,
        HttpContext http, IUserService users, IInsightsService insights, ICustomerHoursService hours,
        CancellationToken ct)
    {
        var (r, deny) = await ResolveAsync(query, http, users, insights, hours, ct);
        if (deny is not null) return deny;
        if (!TryCompanySort(sort, dir, out var order)) return Results.BadRequest(new { error = "Unknown sort." });
        if (!TryPage(listOffset, limit, out var off, out var lim, out var pageError)) return Results.BadRequest(new { error = pageError });
        if (search is { Length: > 200 }) return Results.BadRequest(new { error = "Search is too long." });

        var page = await hours.ListCompaniesAsync(r!.Filter, search, order, off, lim, ct);
        return Results.Ok(new { total = page.Total, items = page.Items.Select(CompanyRowDto) });
    }

    private static async Task<IResult> ListTickets(
        [AsParameters] CustomerHoursQuery query,
        [FromQuery(Name = "q")] string? search,
        [FromQuery(Name = "sort")] string? sort,
        [FromQuery(Name = "dir")] string? dir,
        [FromQuery(Name = "listOffset")] int? listOffset,
        [FromQuery(Name = "limit")] int? limit,
        HttpContext http, IUserService users, IInsightsService insights, ICustomerHoursService hours,
        CancellationToken ct)
    {
        var (r, deny) = await ResolveAsync(query, http, users, insights, hours, ct);
        if (deny is not null) return deny;
        if (!TryTicketSort(sort, dir, out var order)) return Results.BadRequest(new { error = "Unknown sort." });
        if (!TryPage(listOffset, limit, out var off, out var lim, out var pageError)) return Results.BadRequest(new { error = pageError });
        if (search is { Length: > 200 }) return Results.BadRequest(new { error = "Search is too long." });

        var page = await hours.ListTicketsAsync(r!.Filter, search, order, off, lim, ct);
        return Results.Ok(new
        {
            total = page.Total,
            items = page.Items.Select(t => new
            {
                id = t.Id,
                number = t.Number,
                subject = t.Subject,
                companyId = t.CompanyId,
                company = t.CompanyName,
                statusName = t.StatusName,
                statusColor = t.StatusColor,
                statusCategory = t.StatusCategory,
                minutes = t.Minutes,
                uninvoicedMinutes = t.UninvoicedMinutes,
                allTimeMinutes = t.AllTimeMinutes,
                lastEntryDate = t.LastEntryDate,
                agents = t.Agents,
                taskMinutes = t.TaskMinutes,
            }),
        });
    }

    private static async Task<IResult> ListEntries(
        [AsParameters] CustomerHoursQuery query,
        [FromQuery(Name = "ticketId")] Guid? ticketId,
        [FromQuery(Name = "listOffset")] int? listOffset,
        [FromQuery(Name = "limit")] int? limit,
        HttpContext http, IUserService users, IInsightsService insights, ICustomerHoursService hours,
        CancellationToken ct)
    {
        var (r, deny) = await ResolveAsync(query, http, users, insights, hours, ct);
        if (deny is not null) return deny;
        if (!TryPage(listOffset, limit, out var off, out var lim, out var pageError)) return Results.BadRequest(new { error = pageError });

        var page = await hours.ListEntriesAsync(r!.Filter, ticketId, off, lim, ct);
        return Results.Ok(new { total = page.Total, items = page.Items.Select(EntryDto) });
    }

    /// <c>kind=companies</c>: one row per company (with the table's search
    /// and sort); <c>kind=entries</c>: every entry behind the figures.
    private static async Task<IResult> ExportCsv(
        [AsParameters] CustomerHoursQuery query,
        [FromQuery(Name = "kind")] string? kind,
        [FromQuery(Name = "q")] string? search,
        [FromQuery(Name = "sort")] string? sort,
        [FromQuery(Name = "dir")] string? dir,
        HttpContext http, IUserService users, IInsightsService insights, ICustomerHoursService hours,
        IAuditLogger audit, CancellationToken ct)
    {
        var (r, deny) = await ResolveAsync(query, http, users, insights, hours, ct);
        if (deny is not null) return deny;
        if (kind is not ("companies" or "entries")) return Results.BadRequest(new { error = "Unknown export." });
        if (search is { Length: > 200 }) return Results.BadRequest(new { error = "Search is too long." });

        byte[] csv;
        int rows;
        bool truncated;
        if (kind == "companies")
        {
            if (!TryCompanySort(sort, dir, out var order)) return Results.BadRequest(new { error = "Unknown sort." });
            var summary = await hours.GetSummaryAsync(r!.Filter, r.Granularity, r.Clock, ct);
            var page = await hours.ListCompaniesAsync(r.Filter, search, order, 0, CsvRowCap, ct);
            // Only the tasks that carry time in this selection get a column.
            var tasks = summary.Tasks.Where((_, i) => summary.TaskMinutes[i] > 0).ToList();
            csv = CustomerHoursCsv.Companies(page.Items, tasks);
            (rows, truncated) = (page.Items.Count, page.Total > page.Items.Count);
        }
        else
        {
            var page = await hours.ListEntriesAsync(r!.Filter, null, 0, CsvRowCap, ct);
            csv = CustomerHoursCsv.Entries(page.Items);
            (rows, truncated) = (page.Items.Count, page.Total > page.Items.Count);
        }

        var (actor, role) = ActorContext.Resolve(http);
        await audit.LogAsync(new AuditEvent(
            EventType: ExportedEvent,
            Actor: actor, ActorRole: role, Target: kind,
            ClientIp: http.Connection.RemoteIpAddress?.ToString(),
            UserAgent: http.Request.Headers.UserAgent.ToString(),
            Payload: new
            {
                from = r.Filter.Range.From,
                to = r.Filter.Range.To,
                company = query.Company,
                taskIds = r.Filter.TaskIds,
                agentId = r.Filter.AgentId,
                rows,
                truncated,
            }), ct);

        var scope = r.Company is { } c ? $"_{FileSafe(c.Code)}" : r.Filter.Company is not null ? "_no-company" : "";
        var name = $"customer-hours{scope}_{kind}_{r.Filter.Range.From:yyyy-MM-dd}_{r.Filter.Range.To:yyyy-MM-dd}.csv";
        return Results.File(csv, "text/csv; charset=utf-8", name);
    }

    // ---- resolution --------------------------------------------------------

    private static async Task<(Resolved? Resolved, IResult? Deny)> ResolveAsync(
        CustomerHoursQuery q, HttpContext http, IUserService users, IInsightsService insights,
        ICustomerHoursService hours, CancellationToken ct)
    {
        if (await InsightsEndpoints.RequireFlagAsync(http, users, ct) is { } deny) return (null, deny);

        var clock = await insights.GetClockAsync(ct);
        var report = new InsightsEndpoints.ReportQuery(q.Period, q.Offset, q.From, q.To, q.Granularity);
        if (!InsightsRequest.TryResolve(report, clock.Today, out var range, out var granularity, out var error))
            return (null, Results.BadRequest(new { error }));

        var taskIds = (q.TaskIds ?? []).Where(id => id != Guid.Empty).Distinct().ToArray();
        if (taskIds.Length > MaxTaskFilter) return (null, Results.BadRequest(new { error = "Too many tasks selected." }));
        if (q.AgentId == Guid.Empty) return (null, Results.BadRequest(new { error = "Unknown agent." }));

        CompanyScope? scope = null;
        CustomerHoursCompanyInfo? company = null;
        if (!string.IsNullOrWhiteSpace(q.Company))
        {
            if (string.Equals(q.Company.Trim(), "none", StringComparison.OrdinalIgnoreCase))
            {
                scope = new CompanyScope(null);
            }
            else if (Guid.TryParse(q.Company, out var companyId) && companyId != Guid.Empty)
            {
                company = await hours.GetCompanyAsync(companyId, ct);
                if (company is null) return (null, Results.NotFound());
                scope = new CompanyScope(companyId);
            }
            else
            {
                return (null, Results.BadRequest(new { error = "Unknown company." }));
            }
        }

        return (new Resolved(new CustomerHoursFilter(range, taskIds, q.AgentId, scope), granularity, clock, company), null);
    }

    internal static bool TryCompanySort(string? sort, string? dir, out CustomerHoursSort<CustomerHoursCompanySort> order)
    {
        order = new(CustomerHoursCompanySort.Total, true);
        var key = (sort ?? "total").Trim().ToLowerInvariant();
        Guid? taskId = null;
        CustomerHoursCompanySort k;
        if (key.StartsWith("task:", StringComparison.Ordinal))
        {
            if (!Guid.TryParse(key["task:".Length..], out var id)) return false;
            (k, taskId) = (CustomerHoursCompanySort.Task, id);
        }
        else
        {
            switch (key)
            {
                case "name": k = CustomerHoursCompanySort.Name; break;
                case "total": k = CustomerHoursCompanySort.Total; break;
                case "uninvoiced": k = CustomerHoursCompanySort.Uninvoiced; break;
                case "tickets": k = CustomerHoursCompanySort.Tickets; break;
                case "agents": k = CustomerHoursCompanySort.Agents; break;
                case "last": k = CustomerHoursCompanySort.Last; break;
                default: return false;
            }
        }
        if (!TryDescending(dir, k != CustomerHoursCompanySort.Name, out var desc)) return false;
        order = new(k, desc, taskId);
        return true;
    }

    internal static bool TryTicketSort(string? sort, string? dir, out CustomerHoursSort<CustomerHoursTicketSort> order)
    {
        order = new(CustomerHoursTicketSort.Last, true);
        CustomerHoursTicketSort k;
        switch ((sort ?? "last").Trim().ToLowerInvariant())
        {
            case "last": k = CustomerHoursTicketSort.Last; break;
            case "total": k = CustomerHoursTicketSort.Total; break;
            case "uninvoiced": k = CustomerHoursTicketSort.Uninvoiced; break;
            case "alltime": k = CustomerHoursTicketSort.AllTime; break;
            case "number": k = CustomerHoursTicketSort.Number; break;
            default: return false;
        }
        if (!TryDescending(dir, true, out var desc)) return false;
        order = new(k, desc);
        return true;
    }

    private static bool TryDescending(string? dir, bool fallback, out bool descending)
    {
        descending = fallback;
        switch (dir?.Trim().ToLowerInvariant())
        {
            case null or "": return true;
            case "asc": descending = false; return true;
            case "desc": descending = true; return true;
            default: return false;
        }
    }

    private static bool TryPage(int? offset, int? limit, out int off, out int lim, out string? error)
    {
        off = offset ?? 0;
        lim = limit ?? DefaultPageSize;
        error = null;
        if (off < 0) error = "listOffset must not be negative.";
        else if (lim < 1 || lim > MaxPageSize) error = $"limit must be between 1 and {MaxPageSize}.";
        return error is null;
    }

    // ---- DTOs --------------------------------------------------------------

    private static object? CompanyDto(CompanyScope? scope, CustomerHoursCompanyInfo? company) =>
        company is { } c ? new { id = (Guid?)c.Id, name = (string?)c.Name, code = (string?)c.Code, isActive = c.IsActive }
        : scope is not null ? new { id = (Guid?)null, name = (string?)null, code = (string?)null, isActive = true }
        : null;

    private static object CompanyRowDto(CustomerHoursCompanyRow c) => new
    {
        id = c.Id,
        name = c.Name,
        code = c.Code,
        isActive = c.IsActive,
        minutes = c.Minutes,
        uninvoicedMinutes = c.UninvoicedMinutes,
        tickets = c.Tickets,
        agents = c.Agents,
        lastEntryDate = c.LastEntryDate,
        taskMinutes = c.TaskMinutes,
    };

    private static object EntryDto(CustomerHoursEntry e) => new
    {
        id = e.Id,
        date = e.Date,
        startMinutes = e.StartMinutes,
        endMinutes = e.EndMinutes,
        minutes = e.Minutes,
        agent = e.AgentName,
        task = e.TaskName,
        description = e.Description,
        invoiced = e.Invoiced,
        ticketId = e.TicketId,
        ticketNumber = e.TicketNumber,
        ticketSubject = e.TicketSubject,
        company = e.CompanyName,
    };

    private static string FileSafe(string s) =>
        new(s.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '-').Take(40).ToArray());
}
