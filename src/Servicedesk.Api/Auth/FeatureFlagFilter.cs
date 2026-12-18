using Servicedesk.Infrastructure.Auth;

namespace Servicedesk.Api.Auth;

/// The per-user feature flags that guard an API surface. Each maps to one
/// `users` column read through <see cref="IUserService"/>.
public enum UserFeature
{
    Assets,
    AdsolutOrders,
    AdsolutTimesheet,
    TimesheetBackoffice,
    BackofficeForms,
    Timesheet,
    OrderManagement,
    /// v0.1.61 — "Plan in calendars" (Outlook planning from forms).
    CalendarPlanning,
    /// v0.1.67 — Campaigns (bulk mail through the campaign outbox).
    Campaigns,
    /// v0.1.70 — Insights → Customer hours (everyone's ticket time per company).
    CustomerHours,
    /// Calendar schedules (recurring weekly appointment templates in Outlook).
    CalendarSchedules,
    /// Marketing (mail to a separate address list, no tickets involved).
    Marketing,
}

/// A per-user feature flag is an access boundary, not UI visibility: the
/// API behind a flagged feature answers 403 when the caller's flag is off,
/// whatever the role. Layered on top of the role policy (same shape as
/// <c>KbAccessFilter</c> and the Contracts checks). Admins are not exempt —
/// they can switch their own flag on.
///
/// One indexed primary-key read per request, uncached, so revoking a flag
/// takes effect on the very next call.
public static class FeatureFlagFilter
{
    public static TBuilder RequireFeature<TBuilder>(this TBuilder builder, UserFeature feature)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            if (ActorContext.TryGetUserId(http) is not { } userId)
                return Results.Unauthorized();

            var users = http.RequestServices.GetRequiredService<IUserService>();
            if (!await IsEnabledAsync(users, userId, feature, http.RequestAborted))
                return Results.Forbid();

            return await next(context);
        });
        return builder;
    }

    /// Like <see cref="RequireFeature"/>, for an endpoint two features share
    /// (e.g. calendar availability): 403 unless at least one flag is on.
    public static TBuilder RequireAnyFeature<TBuilder>(this TBuilder builder, params UserFeature[] features)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            if (ActorContext.TryGetUserId(http) is not { } userId)
                return Results.Unauthorized();

            var users = http.RequestServices.GetRequiredService<IUserService>();
            foreach (var feature in features)
                if (await IsEnabledAsync(users, userId, feature, http.RequestAborted))
                    return await next(context);
            return Results.Forbid();
        });
        return builder;
    }

    public static async Task<bool> IsEnabledAsync(
        IUserService users, Guid userId, UserFeature feature, CancellationToken ct) => feature switch
    {
        UserFeature.Assets => await users.GetAssetsEnabledAsync(userId, ct),
        UserFeature.AdsolutOrders => await users.GetAdsolutOrdersEnabledAsync(userId, ct),
        UserFeature.AdsolutTimesheet => await users.GetAdsolutTimesheetEnabledAsync(userId, ct),
        UserFeature.TimesheetBackoffice => await users.GetTimesheetBackofficeEnabledAsync(userId, ct),
        UserFeature.BackofficeForms => await users.GetBackofficeFormsEnabledAsync(userId, ct),
        UserFeature.Timesheet => (await users.GetTimesheetFlagsAsync(userId, ct)).Enabled,
        UserFeature.OrderManagement => await users.GetOrderManagementEnabledAsync(userId, ct),
        UserFeature.CalendarPlanning => await users.GetCalendarPlanningEnabledAsync(userId, ct),
        UserFeature.Campaigns => await users.GetCampaignsEnabledAsync(userId, ct),
        UserFeature.CustomerHours => await users.GetCustomerHoursEnabledAsync(userId, ct),
        UserFeature.CalendarSchedules => await users.GetCalendarSchedulesEnabledAsync(userId, ct),
        UserFeature.Marketing => await users.GetMarketingEnabledAsync(userId, ct),
        _ => false,
    };
}
