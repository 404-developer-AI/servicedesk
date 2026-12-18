using Dapper;

namespace Servicedesk.Infrastructure.Auth.Admin;

/// The per-user feature-flag patch of <see cref="UserAdminService"/>: one
/// atomic COALESCE UPDATE under the user's row lock. Customer accounts carry
/// no agent feature flags.
public sealed partial class UserAdminService
{
    public async Task<UpdateFeatureFlagsResult> UpdateFeatureFlagsAsync(
        Guid userId,
        FeatureFlagsUpdate update,
        Guid actingAdminId,
        CancellationToken ct = default)
    {
        if (update.TimesheetEnabled is null
            && update.TimesheetManager is null
            && update.IsIsoMgm is null
            && update.IsIsoDpo is null
            && update.KbEnabled is null
            && update.SearchEnabled is null
            && update.ActivityFeedEnabled is null
            && update.AssetsEnabled is null
            && update.AdsolutTimesheetEnabled is null
            && update.TimesheetBackofficeEnabled is null
            && update.BackofficeFormsEnabled is null
            && update.AdsolutOrdersEnabled is null
            && update.StatisticsRead is null
            && update.StatisticsWrite is null
            && update.ContractsEnabled is null
            && update.FeedbackEnabled is null
            && update.FeedbackOwnOnly is null
            && update.InsightsEnabled is null
            && update.OrderManagementEnabled is null
            && update.CalendarPlanningEnabled is null
            && update.CampaignsEnabled is null
            && update.CustomerHoursEnabled is null
            && update.CalendarSchedulesEnabled is null
            && update.MarketingEnabled is null
            && update.CalendarId is null
            && update.CalendarName is null)
        {
            return new UpdateFeatureFlagsResult.NoChange();
        }

        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);

        var currentRole = await connection.ExecuteScalarAsync<string?>(
            new CommandDefinition(
                "SELECT role_name FROM users WHERE id = @id FOR UPDATE",
                new { id = userId },
                tx,
                cancellationToken: ct));
        if (currentRole is null)
        {
            await tx.RollbackAsync(ct);
            return new UpdateFeatureFlagsResult.UserNotFound();
        }

        if (string.Equals(currentRole, "Customer", StringComparison.Ordinal))
        {
            await tx.RollbackAsync(ct);
            return new UpdateFeatureFlagsResult.CustomerNotAllowed();
        }

        // COALESCE(@param, column) keeps the existing value where the
        // caller sent null. One atomic UPDATE inside the FOR UPDATE row
        // lock — concurrent admins toggling different flags on the same
        // row cannot lose each other's writes.
        await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE users SET
                timesheet_enabled     = COALESCE(@timesheetEnabled,     timesheet_enabled),
                timesheet_manager     = COALESCE(@timesheetManager,     timesheet_manager),
                is_iso_mgm            = COALESCE(@isIsoMgm,             is_iso_mgm),
                is_iso_dpo            = COALESCE(@isIsoDpo,             is_iso_dpo),
                kb_enabled            = COALESCE(@kbEnabled,            kb_enabled),
                search_enabled        = COALESCE(@searchEnabled,        search_enabled),
                activity_feed_enabled = COALESCE(@activityFeedEnabled,  activity_feed_enabled),
                assets_enabled        = COALESCE(@assetsEnabled,        assets_enabled),
                adsolut_timesheet_enabled = COALESCE(@adsolutTimesheetEnabled, adsolut_timesheet_enabled),
                timesheet_backoffice_enabled = COALESCE(@timesheetBackofficeEnabled, timesheet_backoffice_enabled),
                backoffice_forms_enabled = COALESCE(@backofficeFormsEnabled, backoffice_forms_enabled),
                adsolut_orders_enabled = COALESCE(@adsolutOrdersEnabled, adsolut_orders_enabled),
                statistics_read  = COALESCE(@statisticsRead,  statistics_read),
                statistics_write = COALESCE(@statisticsWrite, statistics_write),
                contracts_enabled = COALESCE(@contractsEnabled, contracts_enabled),
                feedback_enabled = COALESCE(@feedbackEnabled, feedback_enabled),
                feedback_own_only = COALESCE(@feedbackOwnOnly, feedback_own_only),
                insights_enabled = COALESCE(@insightsEnabled, insights_enabled),
                order_management_enabled = COALESCE(@orderManagementEnabled, order_management_enabled),
                calendar_planning_enabled = COALESCE(@calendarPlanningEnabled, calendar_planning_enabled),
                campaigns_enabled = COALESCE(@campaignsEnabled, campaigns_enabled),
                customer_hours_enabled = COALESCE(@customerHoursEnabled, customer_hours_enabled),
                calendar_schedules_enabled = COALESCE(@calendarSchedulesEnabled, calendar_schedules_enabled),
                marketing_enabled = COALESCE(@marketingEnabled, marketing_enabled),
                calendar_id   = CASE WHEN @calendarId   IS NULL THEN calendar_id   ELSE NULLIF(@calendarId, '')   END,
                calendar_name = CASE WHEN @calendarName IS NULL THEN calendar_name ELSE NULLIF(@calendarName, '') END
            WHERE id = @id
            """,
            FeatureFlagParameters(userId, update),
            tx,
            cancellationToken: ct));
        await tx.CommitAsync(ct);
        _ = actingAdminId;

        var row = await GetByIdAsync(userId, ct);
        return row is null
            ? new UpdateFeatureFlagsResult.UserNotFound()
            : new UpdateFeatureFlagsResult.Updated(row);
    }

    /// The update's properties bind by name to the @camelCase parameters
    /// (Dapper matches case-insensitively); null keeps the column value.
    private static DynamicParameters FeatureFlagParameters(Guid userId, FeatureFlagsUpdate update)
    {
        var p = new DynamicParameters(update);
        p.Add("id", userId);
        return p;
    }
}
