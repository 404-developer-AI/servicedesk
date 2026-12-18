namespace Servicedesk.Infrastructure.Auth.Admin;

public sealed partial class UserAdminService
{
    /// The whitelisted <see cref="UserAdminRow"/> projection, in constructor
    /// order (Dapper maps positional records by column order).
    private const string UserRowColumns = """
            u.id              AS Id,
                    u.email           AS Email,
                    u.role_name       AS Role,
                    u.auth_mode       AS AuthMode,
                    u.external_subject AS ExternalSubject,
                    u.is_active       AS IsActive,
                    (t.enabled IS TRUE) AS TwoFactorEnabled,
                    u.created_utc     AS CreatedUtc,
                    u.last_login_utc  AS LastLoginUtc,
                    u.timesheet_enabled AS TimesheetEnabled,
                    u.timesheet_manager AS TimesheetManager,
                    u.is_iso_mgm        AS IsIsoMgm,
                    u.is_iso_dpo        AS IsIsoDpo,
                    u.kb_enabled        AS KbEnabled,
                    u.search_enabled    AS SearchEnabled,
                    u.activity_feed_enabled AS ActivityFeedEnabled,
                    u.assets_enabled    AS AssetsEnabled,
                    u.adsolut_timesheet_enabled AS AdsolutTimesheetEnabled,
                    u.timesheet_backoffice_enabled AS TimesheetBackofficeEnabled,
                    u.backoffice_forms_enabled AS BackofficeFormsEnabled,
                    u.adsolut_orders_enabled AS AdsolutOrdersEnabled,
                    u.statistics_read   AS StatisticsRead,
                    u.statistics_write  AS StatisticsWrite,
                    u.contracts_enabled AS ContractsEnabled,
                    u.feedback_enabled  AS FeedbackEnabled,
                    u.feedback_own_only AS FeedbackOwnOnly,
                    u.insights_enabled  AS InsightsEnabled,
                    u.order_management_enabled AS OrderManagementEnabled,
                    u.calendar_planning_enabled AS CalendarPlanningEnabled,
                    u.campaigns_enabled AS CampaignsEnabled,
                    u.calendar_id       AS CalendarId,
                    u.calendar_name     AS CalendarName,
                    u.customer_hours_enabled AS CustomerHoursEnabled,
                    u.calendar_schedules_enabled AS CalendarSchedulesEnabled,
                    u.marketing_enabled AS MarketingEnabled
            """;
}
