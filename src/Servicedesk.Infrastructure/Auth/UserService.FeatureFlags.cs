using Dapper;

namespace Servicedesk.Infrastructure.Auth;

/// The multi-flag reads of <see cref="UserService"/>: /api/auth/me's single
/// SELECT over every per-user feature flag, the Employee Feedback scope and
/// the flags that gate global-search sources.
public sealed partial class UserService
{
    public async Task<UserFeatureFlags> GetFeatureFlagsAsync(Guid userId, CancellationToken ct = default)
    {
        const string sql = """
            SELECT COALESCE(timesheet_enabled, FALSE)            AS TimesheetEnabled,
                   COALESCE(timesheet_manager, FALSE)            AS TimesheetManager,
                   COALESCE(is_iso_mgm, FALSE)                   AS IsoMgm,
                   COALESCE(is_iso_dpo, FALSE)                   AS IsoDpo,
                   COALESCE(kb_enabled, FALSE)                   AS KbEnabled,
                   COALESCE(search_enabled, TRUE)                AS SearchEnabled,
                   COALESCE(activity_feed_enabled, FALSE)        AS ActivityFeedEnabled,
                   COALESCE(assets_enabled, FALSE)               AS AssetsEnabled,
                   COALESCE(adsolut_timesheet_enabled, FALSE)    AS AdsolutTimesheetEnabled,
                   COALESCE(adsolut_orders_enabled, FALSE)       AS AdsolutOrdersEnabled,
                   COALESCE(timesheet_backoffice_enabled, FALSE) AS TimesheetBackofficeEnabled,
                   COALESCE(backoffice_forms_enabled, FALSE)     AS BackofficeFormsEnabled,
                   COALESCE(statistics_read, FALSE)              AS StatisticsRead,
                   COALESCE(statistics_write, FALSE)             AS StatisticsWrite,
                   COALESCE(contracts_enabled, FALSE)            AS ContractsEnabled,
                   COALESCE(insights_enabled, FALSE)             AS InsightsEnabled,
                   COALESCE(feedback_enabled, FALSE)             AS FeedbackEnabled,
                   COALESCE(feedback_own_only, FALSE)            AS FeedbackOwnOnly,
                   COALESCE(order_management_enabled, FALSE)     AS OrderManagementEnabled,
                   COALESCE(calendar_planning_enabled, FALSE)    AS CalendarPlanningEnabled,
                   COALESCE(calendar_schedules_enabled, FALSE)   AS CalendarSchedulesEnabled,
                   COALESCE(campaigns_enabled, FALSE)            AS CampaignsEnabled,
                   COALESCE(customer_hours_enabled, FALSE)       AS CustomerHoursEnabled,
                   COALESCE(marketing_enabled, FALSE)            AS MarketingEnabled
            FROM users WHERE id = @id
            """;
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        var r = await connection.QuerySingleOrDefaultAsync<FeatureFlagsRow>(
            new CommandDefinition(sql, new { id = userId }, cancellationToken: ct));
        if (r is null)
        {
            // Same defaults as the single-flag reads: off, except search.
            return new UserFeatureFlags(TimesheetFlags.None, IsoFlags.None, false, true, false, false,
                false, false, false, false, false, false, false, false, default);
        }
        return new UserFeatureFlags(
            new TimesheetFlags(r.TimesheetEnabled, r.TimesheetManager),
            new IsoFlags(r.IsoMgm, r.IsoDpo),
            r.KbEnabled,
            r.SearchEnabled,
            r.ActivityFeedEnabled,
            r.AssetsEnabled,
            r.AdsolutTimesheetEnabled,
            r.AdsolutOrdersEnabled,
            r.TimesheetBackofficeEnabled,
            r.BackofficeFormsEnabled,
            r.StatisticsRead,
            r.StatisticsWrite,
            r.ContractsEnabled,
            r.InsightsEnabled,
            new FeedbackAccessInfo(r.FeedbackEnabled, r.FeedbackOwnOnly))
        {
            OrderManagementEnabled = r.OrderManagementEnabled,
            CalendarPlanningEnabled = r.CalendarPlanningEnabled,
            CalendarSchedulesEnabled = r.CalendarSchedulesEnabled,
            CampaignsEnabled = r.CampaignsEnabled,
            CustomerHoursEnabled = r.CustomerHoursEnabled,
            MarketingEnabled = r.MarketingEnabled,
        };
    }

    private sealed class FeatureFlagsRow
    {
        public bool TimesheetEnabled { get; set; }
        public bool TimesheetManager { get; set; }
        public bool IsoMgm { get; set; }
        public bool IsoDpo { get; set; }
        public bool KbEnabled { get; set; }
        public bool SearchEnabled { get; set; }
        public bool ActivityFeedEnabled { get; set; }
        public bool AssetsEnabled { get; set; }
        public bool AdsolutTimesheetEnabled { get; set; }
        public bool AdsolutOrdersEnabled { get; set; }
        public bool TimesheetBackofficeEnabled { get; set; }
        public bool BackofficeFormsEnabled { get; set; }
        public bool StatisticsRead { get; set; }
        public bool StatisticsWrite { get; set; }
        public bool ContractsEnabled { get; set; }
        public bool InsightsEnabled { get; set; }
        public bool FeedbackEnabled { get; set; }
        public bool FeedbackOwnOnly { get; set; }
        public bool OrderManagementEnabled { get; set; }
        public bool CalendarPlanningEnabled { get; set; }
        public bool CalendarSchedulesEnabled { get; set; }
        public bool CampaignsEnabled { get; set; }
        public bool CustomerHoursEnabled { get; set; }
        public bool MarketingEnabled { get; set; }
    }

    public async Task<FeedbackAccessInfo> GetFeedbackAccessAsync(Guid userId, CancellationToken ct = default)
    {
        const string sql = """
            SELECT COALESCE(feedback_enabled, FALSE)  AS Enabled,
                   COALESCE(feedback_own_only, FALSE) AS OwnOnly
            FROM users WHERE id = @id
            """;
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        var row = await connection.QuerySingleOrDefaultAsync<FeedbackAccessRow>(
            new CommandDefinition(sql, new { id = userId }, cancellationToken: ct));
        return row is null ? default : new FeedbackAccessInfo(row.Enabled, row.OwnOnly);
    }

    private sealed class FeedbackAccessRow
    {
        public bool Enabled { get; set; }
        public bool OwnOnly { get; set; }
    }

    public async Task<IReadOnlySet<string>> GetSearchFeatureFlagsAsync(Guid userId, CancellationToken ct = default)
    {
        const string sql = """
            SELECT COALESCE(contracts_enabled, FALSE)        AS Contracts,
                   COALESCE(adsolut_orders_enabled, FALSE)   AS AdsolutOrders,
                   COALESCE(adsolut_timesheet_enabled, FALSE) AS AdsolutTimesheet,
                   COALESCE(assets_enabled, FALSE)           AS Assets,
                   COALESCE(feedback_enabled, FALSE)         AS Feedback,
                   COALESCE(feedback_own_only, FALSE)        AS FeedbackOwnOnly,
                   COALESCE(backoffice_forms_enabled, FALSE) AS BackofficeForms,
                   COALESCE(order_management_enabled, FALSE) AS OrderManagement,
                   COALESCE(calendar_schedules_enabled, FALSE) AS CalendarSchedules,
                   COALESCE(campaigns_enabled, FALSE)        AS Campaigns,
                   COALESCE(marketing_enabled, FALSE)        AS Marketing
            FROM users WHERE id = @id
            """;
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        var row = await connection.QuerySingleOrDefaultAsync<SearchFeatureRow>(
            new CommandDefinition(sql, new { id = userId }, cancellationToken: ct));

        var set = new HashSet<string>(StringComparer.Ordinal);
        if (row is null) return set;
        if (row.Contracts) set.Add(Domain.Search.SearchFeature.Contracts);
        if (row.AdsolutOrders) set.Add(Domain.Search.SearchFeature.AdsolutOrders);
        if (row.AdsolutTimesheet) set.Add(Domain.Search.SearchFeature.AdsolutTimesheet);
        if (row.Assets) set.Add(Domain.Search.SearchFeature.Assets);
        if (row.BackofficeForms) set.Add(Domain.Search.SearchFeature.BackofficeForms);
        if (row.OrderManagement) set.Add(Domain.Search.SearchFeature.OrderManagement);
        if (row.Campaigns) set.Add(Domain.Search.SearchFeature.Campaigns);
        if (row.CalendarSchedules) set.Add(Domain.Search.SearchFeature.CalendarSchedules);
        if (row.Marketing) set.Add(Domain.Search.SearchFeature.Marketing);
        // Full feedback access wins over own-only; only one feedback feature is
        // ever added so the search source can pick its scope unambiguously.
        if (row.Feedback) set.Add(Domain.Search.SearchFeature.Feedback);
        else if (row.FeedbackOwnOnly) set.Add(Domain.Search.SearchFeature.FeedbackOwnOnly);
        return set;
    }

    private sealed class SearchFeatureRow
    {
        public bool Contracts { get; set; }
        public bool AdsolutOrders { get; set; }
        public bool AdsolutTimesheet { get; set; }
        public bool Assets { get; set; }
        public bool Feedback { get; set; }
        public bool FeedbackOwnOnly { get; set; }
        public bool BackofficeForms { get; set; }
        public bool OrderManagement { get; set; }
        public bool Campaigns { get; set; }
        public bool CalendarSchedules { get; set; }
        public bool Marketing { get; set; }
    }
}
