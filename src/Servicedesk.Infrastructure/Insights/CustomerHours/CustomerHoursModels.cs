namespace Servicedesk.Infrastructure.Insights.CustomerHours;

/// Which company a customer-hours query is narrowed to. <see cref="CompanyId"/>
/// null = the tickets that have no company.
public sealed record CompanyScope(Guid? CompanyId);

/// The shared filter of every customer-hours query. Dates are server-local
/// calendar dates (timesheet entries carry a local date, never an instant).
/// Empty <see cref="TaskIds"/> = every task; null <see cref="AgentId"/> =
/// everyone; null <see cref="Company"/> = every company.
public sealed record CustomerHoursFilter(
    InsightsRange Range,
    IReadOnlyList<Guid> TaskIds,
    Guid? AgentId = null,
    CompanyScope? Company = null);

/// A timesheet task (task type). <see cref="Slot"/> is its fixed position in
/// the non-absence catalogue and picks the chart colour, so narrowing the
/// task filter never repaints the others.
public sealed record CustomerHoursTask(Guid Id, string Name, bool Archived, int Slot);

/// Headline figures over the whole period. <see cref="Companies"/> counts real
/// companies only; time on tickets without a company is
/// <see cref="NoCompanyMinutes"/>.
public sealed record CustomerHoursTotals(
    int Minutes, int UninvoicedMinutes, int Companies, int Tickets, int Agents, int NoCompanyMinutes);

/// One bucket of the chart; <see cref="Minutes"/> is aligned index-for-index
/// with <see cref="CustomerHoursSummary.Tasks"/>.
public sealed record CustomerHoursBucket(DateOnly Start, DateOnly From, DateOnly To, IReadOnlyList<int> Minutes);

public sealed record CustomerHoursAgent(Guid Id, string Name, int Minutes);

public sealed record CustomerHoursCompanyRef(Guid Id, string Name, int Minutes);

public sealed record CustomerHoursSummary(
    InsightsRange Range,
    InsightsGranularity Granularity,
    string TimeZoneId,
    DateOnly Today,
    IReadOnlyList<CustomerHoursTask> Tasks,
    IReadOnlyList<int> TaskMinutes,
    CustomerHoursTotals Totals,
    IReadOnlyList<CustomerHoursBucket> Buckets,
    IReadOnlyList<CustomerHoursAgent> Agents,
    CustomerHoursCompanyRef? TopCompany);

/// Sort orders of the company table — fixed server-side choices only.
/// <see cref="Task"/> sorts on one task's minutes (the request names it).
public enum CustomerHoursCompanySort { Name, Total, Uninvoiced, Tickets, Agents, Last, Task }

/// Sort orders of a ticket list — fixed server-side choices only.
public enum CustomerHoursTicketSort { Last, Total, Uninvoiced, AllTime, Number }

public sealed record CustomerHoursSort<T>(T Key, bool Descending, Guid? TaskId = null) where T : struct, Enum;

/// One company's period figures. Id null = the "No company" row.
/// <see cref="TaskMinutes"/> holds only the tasks with time.
public sealed record CustomerHoursCompanyRow(
    Guid? Id,
    string? Name,
    string? Code,
    bool IsActive,
    int Minutes,
    int UninvoicedMinutes,
    int Tickets,
    int Agents,
    DateOnly LastEntryDate,
    IReadOnlyDictionary<Guid, int> TaskMinutes);

public sealed record CustomerHoursCompanyPage(int Total, IReadOnlyList<CustomerHoursCompanyRow> Items);

/// One ticket's period figures plus its all-time total (every agent, task
/// and date — the ticket's whole logged time).
public sealed record CustomerHoursTicketRow(
    Guid Id,
    long Number,
    string Subject,
    Guid? CompanyId,
    string? CompanyName,
    string StatusName,
    string StatusColor,
    string StatusCategory,
    int Minutes,
    int UninvoicedMinutes,
    int AllTimeMinutes,
    DateOnly LastEntryDate,
    IReadOnlyList<string> Agents,
    IReadOnlyDictionary<Guid, int> TaskMinutes);

public sealed record CustomerHoursTicketPage(int Total, IReadOnlyList<CustomerHoursTicketRow> Items);

/// One timesheet entry behind the figures (the drill-down and the CSV).
public sealed record CustomerHoursEntry(
    Guid Id,
    DateOnly Date,
    int StartMinutes,
    int EndMinutes,
    int Minutes,
    string AgentName,
    string TaskName,
    string Description,
    bool Invoiced,
    Guid TicketId,
    long TicketNumber,
    string TicketSubject,
    string? CompanyName,
    string? CompanyCode);

public sealed record CustomerHoursEntryPage(int Total, IReadOnlyList<CustomerHoursEntry> Items);

public sealed record CustomerHoursCompanyInfo(Guid Id, string Name, string Code, bool IsActive);
