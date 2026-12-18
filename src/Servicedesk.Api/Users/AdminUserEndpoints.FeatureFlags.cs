using Microsoft.AspNetCore.Mvc;
using Servicedesk.Api.Auth;
using Servicedesk.Infrastructure.Audit;
using Servicedesk.Infrastructure.Auth;
using Servicedesk.Infrastructure.Auth.Admin;

namespace Servicedesk.Api.Users;

/// PUT /api/admin/users/{id}/feature-flags — patches any subset of the
/// per-user feature flags and audits the full resulting set.
public static partial class AdminUserEndpoints
{
    private static async Task<IResult> UpdateFeatureFlags(
        Guid id,
        [FromBody] FeatureFlagsUpdate update,
        HttpContext httpContext,
        IUserAdminService admin,
        IAuditLogger audit,
        CancellationToken ct)
    {
        var adminId = ActorContext.TryGetUserId(httpContext);
        if (adminId is null) return Results.Unauthorized();

        if (update.CalendarId is { Length: > 1000 })
            return Results.BadRequest(new { error = "Calendar id is too long." });
        if (update.CalendarName is { Length: > 200 })
            return Results.BadRequest(new { error = "Calendar name is too long." });

        var result = await admin.UpdateFeatureFlagsAsync(id, update, adminId.Value, ct);
        return result switch
        {
            UpdateFeatureFlagsResult.Updated updated =>
                await LogAndReturnAsync(httpContext, audit,
                    AuthEventTypes.UserFeatureFlagsChanged,
                    target: updated.Row.Id.ToString(),
                    payload: new
                    {
                        email = updated.Row.Email,
                        timesheet_enabled = updated.Row.TimesheetEnabled,
                        timesheet_manager = updated.Row.TimesheetManager,
                        is_iso_mgm = updated.Row.IsIsoMgm,
                        is_iso_dpo = updated.Row.IsIsoDpo,
                        kb_enabled = updated.Row.KbEnabled,
                        search_enabled = updated.Row.SearchEnabled,
                        activity_feed_enabled = updated.Row.ActivityFeedEnabled,
                        assets_enabled = updated.Row.AssetsEnabled,
                        adsolut_timesheet_enabled = updated.Row.AdsolutTimesheetEnabled,
                        timesheet_backoffice_enabled = updated.Row.TimesheetBackofficeEnabled,
                        backoffice_forms_enabled = updated.Row.BackofficeFormsEnabled,
                        adsolut_orders_enabled = updated.Row.AdsolutOrdersEnabled,
                        statistics_read = updated.Row.StatisticsRead,
                        statistics_write = updated.Row.StatisticsWrite,
                        contracts_enabled = updated.Row.ContractsEnabled,
                        feedback_enabled = updated.Row.FeedbackEnabled,
                        feedback_own_only = updated.Row.FeedbackOwnOnly,
                        insights_enabled = updated.Row.InsightsEnabled,
                        order_management_enabled = updated.Row.OrderManagementEnabled,
                        calendar_planning_enabled = updated.Row.CalendarPlanningEnabled,
                        campaigns_enabled = updated.Row.CampaignsEnabled,
                        customer_hours_enabled = updated.Row.CustomerHoursEnabled,
                        calendar_schedules_enabled = updated.Row.CalendarSchedulesEnabled,
                        marketing_enabled = updated.Row.MarketingEnabled,
                        calendar_id = updated.Row.CalendarId,
                        calendar_name = updated.Row.CalendarName,
                    },
                    body: updated.Row,
                    statusCode: StatusCodes.Status200OK,
                    ct: ct),
            UpdateFeatureFlagsResult.UserNotFound => Results.NotFound(),
            UpdateFeatureFlagsResult.CustomerNotAllowed =>
                Results.Conflict(new { error = "Feature flags are only available for Agent and Admin accounts." }),
            UpdateFeatureFlagsResult.NoChange => Results.Ok(),
            _ => Results.Problem("Unhandled feature-flags result."),
        };
    }
}
