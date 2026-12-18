namespace Servicedesk.Domain.Search;

/// Identifiers for each search source. Kept as constants (not an enum) so
/// the strings travel unchanged across the API boundary and URL search
/// params.
public static class SearchSourceKind
{
    public const string Tickets = "tickets";
    public const string Contacts = "contacts";
    public const string Companies = "companies";
    public const string Settings = "settings";
    public const string IntakeTemplates = "intake-templates";
    public const string IntakeSubmissions = "intake-submissions";
    public const string Triggers = "triggers";
    public const string KbArticles = "kb-articles";
    public const string Timesheet = "timesheet";
    public const string Surveys = "surveys";
    public const string Assets = "assets";
    public const string AdsolutSalesReceipts = "adsolut-sales-receipts";
    public const string AdsolutOrders = "adsolut-orders";
    public const string AdsolutArticles = "adsolut-articles";
    public const string AdsolutContracts = "adsolut-contracts";
    public const string M365Mailboxes = "m365-mailboxes";
    public const string SophosTenants = "sophos-tenants";
    public const string Signatures = "signatures";
    public const string ReportTemplates = "report-templates";
    public const string EmployeeFeedback = "employee-feedback";
    // v0.0.103 - checklist items on tickets (hit -> the ticket) and the
    // admin template catalogue.
    public const string ChecklistItems = "checklist-items";
    public const string ChecklistTemplates = "checklist-templates";
    // v0.1.52 - filled forms on tickets (hit -> the ticket, form opened).
    // Agents/admins only, queue-scoped like tickets.
    public const string TicketForms = "ticket-forms";
    // v0.1.54 - the Back office forms work list (hit -> /backoffice-forms
    // with the form opened). Flag holders only, not queue-scoped.
    public const string BackofficeForms = "backoffice-forms";
    // v0.1.54 - replies on internal notes (hit -> the ticket, reply in view).
    // Agents/admins only, queue-scoped like tickets.
    public const string NoteReplies = "note-replies";
    // v0.1.0 - customer-portal accounts (registrations, invited users);
    // hit -> the linked contact. Agents/admins only.
    public const string PortalAccounts = "portal-accounts";
    // v0.1.10 - per-client notes on Assets → Remote Desktop; hit -> the
    // Remote Desktop tab with that client's notes opened. Agents/admins only.
    public const string RemoteDesktopNotes = "remote-desktop-notes";
    // v0.1.30 - IP block/whitelist rules and open block proposals; hit ->
    // Settings → IP blocking filtered to that address. Admins only.
    public const string IpRules = "ip-rules";
    // v0.1.59 - TD SYNNEX orders (Order Management); hit -> the dashboard
    // with the order opened. order_management_enabled holders only.
    public const string TdSynnexOrders = "tdsynnex-orders";
    // v0.1.67 - Campaigns (bulk mail); hit -> the campaign page.
    // campaigns_enabled holders only.
    public const string Campaigns = "campaigns";
    // v0.1.67 - maintenance plans (planner); hit -> the planner with the
    // plan opened. campaigns_enabled holders only.
    public const string MaintenancePlans = "maintenance-plans";
    // Calendar schedules: weekly appointment templates + planned weeks;
    // hit -> /schedules with that template or week opened.
    // calendar_schedules_enabled holders only.
    public const string CalendarSchedules = "calendar-schedules";
    // Marketing addresses (the separate mailing list, not contacts);
    // hit -> /marketing with the address opened. marketing_enabled only.
    public const string MarketingSubscribers = "marketing-subscribers";
    // Marketing mail templates; hit -> /marketing/templates/{id}.
    // marketing_enabled only.
    public const string MarketingTemplates = "marketing-templates";
    public const string MarketingMailings = "marketing-mailings";
    public const string MarketingForms = "marketing-forms";
}

/// Per-user feature flags that gate availability of certain search sources.
/// Loaded once into the <see cref="SearchPrincipal"/> so a source can decide
/// in <c>IsAvailableFor</c> (synchronously, no DB) whether the user may use
/// it — keeping sources the user has no access to out of the search dropdown
/// entirely, instead of showing an empty tab. Customers never reach these.
public static class SearchFeature
{
    /// Gates the Adsolut/Wolters-Kluwer "Contracts" family: contracts,
    /// articles, report templates, and the M365/Sophos protection sources.
    public const string Contracts = "contracts";

    /// Gates the Adsolut Orders source.
    public const string AdsolutOrders = "adsolutOrders";

    /// Gates the Assets family: TRMM assets and Remote Desktop notes.
    public const string Assets = "assets";

    /// Gates the Adsolut sales-receipts (mirrored timesheet) source.
    public const string AdsolutTimesheet = "adsolutTimesheet";

    /// Gates the Employee Feedback board source for FULL-access users
    /// (feedback_enabled) — every row is searchable.
    public const string Feedback = "feedback";

    /// v0.0.90 — gates the Employee Feedback source for RESTRICTED users
    /// (feedback_own_only): the source is available but
    /// <see cref="Servicedesk.Domain.Search"/> consumers scope results to the
    /// user's own rows. Mutually exclusive with <see cref="Feedback"/> — a
    /// principal never carries both (full wins at flag-resolution time).
    public const string FeedbackOwnOnly = "feedbackOwnOnly";

    /// v0.1.54 — gates the Back office forms source (backoffice_forms_enabled).
    public const string BackofficeForms = "backofficeForms";

    /// v0.1.59 — gates the TD SYNNEX orders source (order_management_enabled).
    public const string OrderManagement = "orderManagement";

    /// v0.1.67 — gates the Campaigns source (campaigns_enabled).
    public const string Campaigns = "campaigns";

    /// Gates the Calendar schedules source (calendar_schedules_enabled).
    public const string CalendarSchedules = "calendarSchedules";

    /// Gates the Marketing sources: addresses and templates (marketing_enabled).
    public const string Marketing = "marketing";
}

/// Sort order for the full-page search. Parsed from the `sort` query param
/// (Relevance is the fallback for unknown values). Every source maps it onto
/// a fixed set of ORDER BY constants — never interpolated user input. Sources
/// without a meaningful timestamp simply ignore non-Relevance values;
/// <see cref="Status"/> is only meaningful for the tickets source (open
/// before closed).
public enum SearchSort
{
    Relevance,
    Newest,
    Oldest,
    Status,
}

/// A single request to the search façade. <see cref="Type"/> is null for
/// the dropdown query (top-N each); non-null for the full results page
/// (single source, paginated).
///
/// <see cref="Kinds"/> scopes the dropdown to the sources configured in
/// Search.QuickSources (null = no restriction). <see cref="QuickMode"/> tells
/// a source it is serving the dropdown — the tickets source then partitions
/// its top-N into open and closed tickets instead of one flat list.
public sealed record SearchRequest(
    string Query,
    string? Type,
    int Limit,
    int Offset,
    IReadOnlyList<string>? Kinds = null,
    bool QuickMode = false,
    SearchSort Sort = SearchSort.Relevance,
    // v0.1.26 — false: message bodies are searched in the most recent
    // Search.RecentMessageWindow messages only (fast); true: all of them.
    bool Deep = false);

/// Results grouped by source. The dropdown consumes all groups; the full
/// page consumes the single group matching <see cref="SearchRequest.Type"/>.
public sealed record SearchResults(
    IReadOnlyList<SearchGroup> Groups,
    int TotalHits);

/// <see cref="PartitionTotals"/> is only set by the tickets source in quick
/// mode: total match counts per partition ("open"/"closed") so the dropdown
/// can render a "+N more" hint per section. Null everywhere else.
public sealed record SearchGroup(
    string Kind,
    IReadOnlyList<SearchHit> Hits,
    int TotalInGroup,
    bool HasMore,
    IReadOnlyDictionary<string, int>? PartitionTotals = null,
    // v0.1.26 — the group searched recent messages only and older ones
    // exist; the UI shows "N+" and offers "Search older messages too".
    bool Partial = false);

/// One hit in the result set. <see cref="Kind"/> lets the UI pick the
/// right icon/route; <see cref="EntityId"/> is the clickable target.
/// <see cref="Snippet"/> is pre-rendered on the server with match markers.
public sealed record SearchHit(
    string Kind,
    string EntityId,
    string Title,
    string? Snippet,
    double Rank,
    IReadOnlyDictionary<string, string?>? Meta = null);
