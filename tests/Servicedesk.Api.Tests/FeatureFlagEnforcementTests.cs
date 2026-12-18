using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Servicedesk.Api.Auth;
using Servicedesk.Api.Tests.TestInfrastructure;
using Servicedesk.Domain.Search;
using Servicedesk.Infrastructure.Search;
using Xunit;

namespace Servicedesk.Api.Tests;

/// A per-user feature flag is an access boundary, enforced server-side
/// (found 2026-10-09: these routes served data to any agent regardless of
/// the flag). Every route behind a flag answers 403 for an agent with the
/// flag off — the handler never runs, so no DB is needed.
public sealed class FeatureFlagEnforcementTests : IClassFixture<SharedHostFixture>
{
    private readonly SharedHostFixture _hosts;

    public FeatureFlagEnforcementTests(SharedHostFixture hosts)
    {
        _hosts = hosts;
        hosts.Reset();
    }

    [Theory]
    // assets_enabled
    [InlineData("GET", "/api/assets/")]
    [InlineData("GET", "/api/assets/builds")]
    [InlineData("GET", "/api/assets/sync-state")]
    [InlineData("GET", "/api/assets/00000000-0000-0000-0000-000000000001")]
    [InlineData("GET", "/api/assets/remote-desktop/")]
    [InlineData("GET", "/api/assets/remote-desktop/export.csv")]
    [InlineData("GET", "/api/assets/remote-desktop/clients/1/notes")]
    // adsolut_orders_enabled
    [InlineData("GET", "/api/orders")]
    [InlineData("GET", "/api/orders/picker?q=a")]
    [InlineData("GET", "/api/orders/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/orders/sync")]
    [InlineData("GET", "/api/tickets/00000000-0000-0000-0000-000000000001/orders")]
    // adsolut_timesheet_enabled
    [InlineData("GET", "/api/timesheet/adsolut/receipts")]
    [InlineData("GET", "/api/timesheet/adsolut/receipts/00000000-0000-0000-0000-000000000001")]
    [InlineData("GET", "/api/timesheet/adsolut/receipts/00000000-0000-0000-0000-000000000001/hours")]
    // timesheet_backoffice_enabled
    [InlineData("GET", "/api/timesheet/backoffice/resolved?year=2026&month=9")]
    [InlineData("GET", "/api/timesheet/backoffice/cwi?year=2026&month=9")]
    [InlineData("GET", "/api/timesheet/backoffice/tickets/00000000-0000-0000-0000-000000000001/hours")]
    // timesheet_enabled
    [InlineData("GET", "/api/timesheet/entries/?date=2026-10-13")]
    // backoffice_forms_enabled
    [InlineData("GET", "/api/backoffice-forms/")]
    [InlineData("GET", "/api/backoffice-forms/counts")]
    [InlineData("GET", "/api/backoffice-forms/templates")]
    [InlineData("GET", "/api/backoffice-forms/00000000-0000-0000-0000-000000000001")]
    [InlineData("GET", "/api/backoffice-forms/presence")]
    [InlineData("GET", "/api/backoffice-forms/ticket/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/backoffice-forms/00000000-0000-0000-0000-000000000001/handle")]
    [InlineData("POST", "/api/backoffice-forms/00000000-0000-0000-0000-000000000001/reopen")]
    // campaigns_enabled (v0.1.67 — Campaigns / bulk mail)
    [InlineData("GET", "/api/campaigns/")]
    [InlineData("GET", "/api/campaigns/tokens")]
    [InlineData("GET", "/api/campaigns/attention")]
    [InlineData("GET", "/api/settings/campaigns")]
    [InlineData("POST", "/api/campaigns/")]
    [InlineData("GET", "/api/campaigns/00000000-0000-0000-0000-000000000001")]
    [InlineData("PATCH", "/api/campaigns/00000000-0000-0000-0000-000000000001")]
    [InlineData("DELETE", "/api/campaigns/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/campaigns/00000000-0000-0000-0000-000000000001/duplicate")]
    [InlineData("POST", "/api/campaigns/00000000-0000-0000-0000-000000000001/tickets")]
    [InlineData("POST", "/api/campaigns/00000000-0000-0000-0000-000000000001/tickets/from-project")]
    [InlineData("POST", "/api/campaigns/00000000-0000-0000-0000-000000000001/tickets/remove")]
    [InlineData("PUT", "/api/campaigns/00000000-0000-0000-0000-000000000001/tickets/proposed")]
    [InlineData("PUT", "/api/campaigns/00000000-0000-0000-0000-000000000001/tickets/00000000-0000-0000-0000-000000000002/decision")]
    [InlineData("GET", "/api/campaigns/00000000-0000-0000-0000-000000000001/preview/00000000-0000-0000-0000-000000000002")]
    [InlineData("POST", "/api/campaigns/00000000-0000-0000-0000-000000000001/plan")]
    [InlineData("POST", "/api/campaigns/00000000-0000-0000-0000-000000000001/rounds")]
    [InlineData("POST", "/api/campaigns/00000000-0000-0000-0000-000000000001/cancel-queued")]
    [InlineData("POST", "/api/campaigns/00000000-0000-0000-0000-000000000001/retry-failed")]
    // campaigns_enabled also guards the maintenance planner (v0.1.67)
    [InlineData("GET", "/api/maintenance/plans")]
    [InlineData("GET", "/api/maintenance/plans/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/maintenance/plans")]
    [InlineData("PUT", "/api/maintenance/plans/00000000-0000-0000-0000-000000000001")]
    [InlineData("DELETE", "/api/maintenance/plans/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/maintenance/plans/00000000-0000-0000-0000-000000000001/start-now")]
    [InlineData("GET", "/api/maintenance/tokens")]
    [InlineData("GET", "/api/maintenance/members/00000000-0000-0000-0000-000000000001/notes")]
    [InlineData("POST", "/api/maintenance/members/00000000-0000-0000-0000-000000000001/notes")]
    [InlineData("PUT", "/api/maintenance/members/00000000-0000-0000-0000-000000000001/notes/00000000-0000-0000-0000-000000000002")]
    [InlineData("DELETE", "/api/maintenance/members/00000000-0000-0000-0000-000000000001/notes/00000000-0000-0000-0000-000000000002")]
    // contracts_enabled (in-handler check) — Microsoft 365 matching mailboxes + report exclusion
    [InlineData("GET", "/api/contracts/m365/companies/00000000-0000-0000-0000-000000000001/mailboxes")]
    [InlineData("PUT", "/api/contracts/m365/companies/00000000-0000-0000-0000-000000000001/mailboxes/00000000-0000-0000-0000-000000000002/excluded")]
    // customer_hours_enabled (v0.1.70 — Insights → Customer hours)
    [InlineData("GET", "/api/insights/customer-hours")]
    [InlineData("GET", "/api/insights/customer-hours/companies")]
    [InlineData("GET", "/api/insights/customer-hours/tickets")]
    [InlineData("GET", "/api/insights/customer-hours/entries")]
    [InlineData("GET", "/api/insights/customer-hours/export.csv?kind=entries")]
    // calendar_planning_enabled (v0.1.61 — Outlook planning from forms)
    [InlineData("GET", "/api/calendar/availability?userIds=00000000-0000-0000-0000-000000000001&start=2026-11-23T08:00:00Z&end=2026-11-23T10:00:00Z")]
    // calendar_schedules_enabled (v0.1.74 — recurring Outlook schedules)
    [InlineData("GET", "/api/calendar-schedules/config")]
    [InlineData("GET", "/api/calendar-schedules/templates")]
    [InlineData("GET", "/api/calendar-schedules/templates/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/calendar-schedules/templates")]
    [InlineData("PUT", "/api/calendar-schedules/templates/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/calendar-schedules/templates/00000000-0000-0000-0000-000000000001/archive")]
    [InlineData("GET", "/api/calendar-schedules/weeks")]
    [InlineData("GET", "/api/calendar-schedules/weeks/draft?templateId=00000000-0000-0000-0000-000000000001&weekStart=2026-12-07")]
    [InlineData("GET", "/api/calendar-schedules/weeks/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/calendar-schedules/weeks")]
    [InlineData("PUT", "/api/calendar-schedules/weeks/00000000-0000-0000-0000-000000000001")]
    [InlineData("DELETE", "/api/calendar-schedules/weeks/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/calendar-schedules/weeks/00000000-0000-0000-0000-000000000001/retry")]
    // marketing_enabled (Marketing — separate address list)
    [InlineData("POST", "/api/marketing/ai/page")]
    [InlineData("POST", "/api/marketing/ai/design")]
    [InlineData("GET", "/api/marketing/images")]
    [InlineData("GET", "/api/marketing/config")]
    [InlineData("GET", "/api/marketing/addresses")]
    [InlineData("GET", "/api/marketing/addresses/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/marketing/addresses")]
    [InlineData("PUT", "/api/marketing/addresses/00000000-0000-0000-0000-000000000001")]
    [InlineData("DELETE", "/api/marketing/addresses/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/marketing/addresses/tags")]
    [InlineData("GET", "/api/marketing/tags")]
    [InlineData("POST", "/api/marketing/tags")]
    [InlineData("PUT", "/api/marketing/tags/00000000-0000-0000-0000-000000000001")]
    [InlineData("DELETE", "/api/marketing/tags/00000000-0000-0000-0000-000000000001")]
    [InlineData("GET", "/api/marketing/segments")]
    [InlineData("POST", "/api/marketing/segments")]
    [InlineData("PUT", "/api/marketing/segments/00000000-0000-0000-0000-000000000001")]
    [InlineData("DELETE", "/api/marketing/segments/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/marketing/segments/reach")]
    [InlineData("GET", "/api/marketing/categories")]
    [InlineData("POST", "/api/marketing/categories")]
    [InlineData("PUT", "/api/marketing/categories/00000000-0000-0000-0000-000000000001")]
    [InlineData("GET", "/api/marketing/exclusions")]
    [InlineData("POST", "/api/marketing/exclusions/opt-out")]
    [InlineData("POST", "/api/marketing/exclusions/clear-opt-outs")]
    [InlineData("POST", "/api/marketing/exclusions/block")]
    [InlineData("POST", "/api/marketing/exclusions/unblock")]
    [InlineData("POST", "/api/marketing/import/inspect")]
    [InlineData("POST", "/api/marketing/import")]
    [InlineData("GET", "/api/marketing/templates")]
    [InlineData("POST", "/api/marketing/templates")]
    [InlineData("GET", "/api/marketing/templates/00000000-0000-0000-0000-000000000001")]
    [InlineData("PUT", "/api/marketing/templates/00000000-0000-0000-0000-000000000001")]
    [InlineData("DELETE", "/api/marketing/templates/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/marketing/preview")]
    [InlineData("POST", "/api/marketing/test-mail")]
    [InlineData("POST", "/api/marketing/ai")]
    [InlineData("POST", "/api/marketing/images")]
    [InlineData("GET", "/api/marketing/images/00000000-0000-0000-0000-000000000001")]
    [InlineData("GET", "/api/marketing/mailings")]
    [InlineData("POST", "/api/marketing/mailings")]
    [InlineData("GET", "/api/marketing/mailings/00000000-0000-0000-0000-000000000001")]
    [InlineData("PUT", "/api/marketing/mailings/00000000-0000-0000-0000-000000000001")]
    [InlineData("DELETE", "/api/marketing/mailings/00000000-0000-0000-0000-000000000001")]
    [InlineData("GET", "/api/marketing/mailings/00000000-0000-0000-0000-000000000001/check")]
    [InlineData("GET", "/api/marketing/mailings/00000000-0000-0000-0000-000000000001/preview")]
    [InlineData("GET", "/api/marketing/mailings/00000000-0000-0000-0000-000000000001/recipients")]
    [InlineData("POST", "/api/marketing/mailings/00000000-0000-0000-0000-000000000001/send")]
    [InlineData("POST", "/api/marketing/mailings/00000000-0000-0000-0000-000000000001/pause")]
    [InlineData("POST", "/api/marketing/mailings/00000000-0000-0000-0000-000000000001/resume")]
    [InlineData("POST", "/api/marketing/mailings/00000000-0000-0000-0000-000000000001/cancel")]
    [InlineData("POST", "/api/marketing/mailings/00000000-0000-0000-0000-000000000001/retry")]
    [InlineData("GET", "/api/marketing/status")]
    [InlineData("GET", "/api/marketing/overview")]
    [InlineData("GET", "/api/marketing/mailings/00000000-0000-0000-0000-000000000001/links")]
    [InlineData("POST", "/api/marketing/mailings/00000000-0000-0000-0000-000000000001/resend")]
    [InlineData("GET", "/api/marketing/mailings/00000000-0000-0000-0000-000000000001/test")]
    [InlineData("POST", "/api/marketing/mailings/00000000-0000-0000-0000-000000000001/winner")]
    [InlineData("GET", "/api/marketing/forms")]
    [InlineData("POST", "/api/marketing/forms")]
    [InlineData("PUT", "/api/marketing/forms/00000000-0000-0000-0000-000000000001")]
    [InlineData("DELETE", "/api/marketing/forms/00000000-0000-0000-0000-000000000001")]
    [InlineData("GET", "/api/marketing/review")]
    [InlineData("POST", "/api/marketing/review/00000000-0000-0000-0000-000000000001/ticket")]
    [InlineData("POST", "/api/marketing/review/00000000-0000-0000-0000-000000000001/dismiss")]
    // order_management_enabled (v0.1.59 — TD SYNNEX orders)
    [InlineData("GET", "/api/order-management/summary")]
    [InlineData("GET", "/api/order-management/orders")]
    [InlineData("GET", "/api/order-management/orders/picker?q=a")]
    [InlineData("GET", "/api/order-management/orders/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/order-management/sync")]
    [InlineData("GET", "/api/tickets/00000000-0000-0000-0000-000000000001/tdsynnex-orders")]
    [InlineData("POST", "/api/tickets/00000000-0000-0000-0000-000000000001/tdsynnex-orders/00000000-0000-0000-0000-000000000002")]
    [InlineData("DELETE", "/api/tickets/00000000-0000-0000-0000-000000000001/tdsynnex-orders/00000000-0000-0000-0000-000000000002")]
    public async Task Agent_without_flag_gets_403(string method, string url)
    {
        var factory = _hosts.Base;
        var (client, _) = await ClientAsync(factory, "Agent");

        var request = new HttpRequestMessage(new HttpMethod(method), url);
        // Write routes bind a JSON body before the filter runs; an empty one
        // would 400 in binding and hide whether the gate holds.
        if (method is "POST" or "PUT" or "PATCH") request.Content = JsonContent.Create(new { });
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("Agent")]
    [InlineData("Admin")]
    public async Task The_flag_alone_decides_whatever_the_role(string role)
    {
        var factory = _hosts.Base;
        var (client, userId) = await ClientAsync(factory, role);

        var off = await client.GetAsync("/api/assets/sync-state");
        factory.Users.AssetsEnabled[userId] = true;

        Assert.Equal(HttpStatusCode.Forbidden, off.StatusCode);
        // Past the gate the handler runs and fails on the test host's
        // unreachable database — what matters is that it is no longer a 403.
        try
        {
            var on = await client.GetAsync("/api/assets/sync-state");
            Assert.NotEqual(HttpStatusCode.Forbidden, on.StatusCode);
        }
        catch (NpgsqlException)
        {
            // Reached the repository: the gate let the request through.
        }
    }

    [Theory]
    [InlineData("resolved")]
    [InlineData("cwi")]
    public async Task Backoffice_checks_need_the_backoffice_flag(string context)
    {
        var factory = _hosts.Base;
        var (client, userId) = await ClientAsync(factory, "Agent");
        factory.Users.AdsolutTimesheetEnabled[userId] = true; // the other flag doesn't count

        var response = await client.PostAsJsonAsync("/api/timesheet/backoffice/checks",
            new { context, ids = new[] { Guid.NewGuid() }, @checked = true });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Adsolut_checks_need_the_adsolut_timesheet_flag()
    {
        var factory = _hosts.Base;
        var (client, userId) = await ClientAsync(factory, "Agent");
        factory.Users.TimesheetBackofficeEnabled[userId] = true; // the other flag doesn't count

        var response = await client.PostAsJsonAsync("/api/timesheet/backoffice/checks",
            new { context = "adsolut", ids = new[] { Guid.NewGuid() }, @checked = true });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Flag_lookup_maps_each_feature_to_its_own_flag()
    {
        var users = new FakeUserService();
        var userId = Guid.NewGuid();
        users.AssetsEnabled[userId] = true;
        users.TimesheetManagers[userId] = true; // fake returns timesheet Enabled = true

        Assert.True(await FeatureFlagFilter.IsEnabledAsync(users, userId, UserFeature.Assets, default));
        Assert.True(await FeatureFlagFilter.IsEnabledAsync(users, userId, UserFeature.Timesheet, default));
        Assert.False(await FeatureFlagFilter.IsEnabledAsync(users, userId, UserFeature.AdsolutOrders, default));
        Assert.False(await FeatureFlagFilter.IsEnabledAsync(users, userId, UserFeature.AdsolutTimesheet, default));
        Assert.False(await FeatureFlagFilter.IsEnabledAsync(users, userId, UserFeature.TimesheetBackoffice, default));
        Assert.False(await FeatureFlagFilter.IsEnabledAsync(users, userId, UserFeature.BackofficeForms, default));

        users.BackofficeFormsEnabled[userId] = true;
        Assert.True(await FeatureFlagFilter.IsEnabledAsync(users, userId, UserFeature.BackofficeForms, default));
        Assert.False(await FeatureFlagFilter.IsEnabledAsync(users, userId, UserFeature.TimesheetBackoffice, default));

        Assert.False(await FeatureFlagFilter.IsEnabledAsync(users, userId, UserFeature.CalendarPlanning, default));
        users.CalendarPlanningEnabled[userId] = true;
        Assert.True(await FeatureFlagFilter.IsEnabledAsync(users, userId, UserFeature.CalendarPlanning, default));

        Assert.False(await FeatureFlagFilter.IsEnabledAsync(users, userId, UserFeature.Campaigns, default));
        users.CampaignsEnabled[userId] = true;
        Assert.True(await FeatureFlagFilter.IsEnabledAsync(users, userId, UserFeature.Campaigns, default));

        Assert.False(await FeatureFlagFilter.IsEnabledAsync(users, userId, UserFeature.CalendarSchedules, default));
        users.CalendarSchedulesEnabled[userId] = true;
        Assert.True(await FeatureFlagFilter.IsEnabledAsync(users, userId, UserFeature.CalendarSchedules, default));
    }

    [Fact]
    public async Task Calendar_schedules_need_their_own_flag_also_for_admins()
    {
        var factory = _hosts.Base;
        var (client, userId) = await ClientAsync(factory, "Admin");
        factory.Users.CalendarPlanningEnabled[userId] = true; // form planning doesn't open schedules

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/calendar-schedules/templates")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync(
            "/api/calendar-schedules/weeks/00000000-0000-0000-0000-000000000001")).StatusCode);
    }

    [Fact]
    public async Task Availability_opens_for_either_calendar_flag()
    {
        var factory = _hosts.Base;
        var (client, userId) = await ClientAsync(factory, "Agent");
        const string url = "/api/calendar/availability?userIds=00000000-0000-0000-0000-000000000001&start=2026-11-23T08:00:00Z&end=2026-11-23T10:00:00Z";

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(url)).StatusCode);
        factory.Users.CalendarSchedulesEnabled[userId] = true;
        try
        {
            Assert.NotEqual(HttpStatusCode.Forbidden, (await client.GetAsync(url)).StatusCode);
        }
        catch (NpgsqlException)
        {
            // Reached the database: the gate let the request through.
        }
    }

    [Fact]
    public async Task Schedule_search_gives_zero_hits_without_the_flag()
    {
        // null! data source: an unavailable principal must never reach the DB.
        var src = new CalendarScheduleSearchSource(null!);
        var plainAgent = new SearchPrincipal(Guid.NewGuid(), "Agent", Array.Empty<Guid>());

        Assert.False(src.IsAvailableFor(plainAgent));
        Assert.False(src.IsAvailableFor(new SearchPrincipal(Guid.NewGuid(), "Admin", null))); // admins included
        var result = await src.SearchAsync(new SearchRequest("monitoring", null, 10, 0), plainAgent, default);
        Assert.Empty(result.Hits);
        Assert.True(src.IsAvailableFor(new SearchPrincipal(Guid.NewGuid(), "Agent", Array.Empty<Guid>(),
            new HashSet<string> { SearchFeature.CalendarSchedules })));
    }

    [Fact]
    public async Task Customer_hours_need_their_own_flag_on_top_of_insights_also_for_admins()
    {
        var factory = _hosts.Base;
        var (client, userId) = await ClientAsync(factory, "Admin");

        factory.Users.InsightsEnabled[userId] = true; // Insights alone does not open customer hours
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/insights/customer-hours")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/insights/customer-hours/export.csv?kind=companies")).StatusCode);

        factory.Users.InsightsEnabled.TryRemove(userId, out _);
        factory.Users.CustomerHoursEnabled[userId] = true; // nor does the customer-hours flag without Insights
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/insights/customer-hours/companies")).StatusCode);

        Assert.True(await FeatureFlagFilter.IsEnabledAsync(factory.Users, userId, UserFeature.CustomerHours, default));
        Assert.False(await FeatureFlagFilter.IsEnabledAsync(factory.Users, Guid.NewGuid(), UserFeature.CustomerHours, default));
    }

    [Fact]
    public async Task Backoffice_forms_need_their_own_flag_also_for_admins()
    {
        var factory = _hosts.Base;
        var (client, userId) = await ClientAsync(factory, "Admin");
        factory.Users.TimesheetBackofficeEnabled[userId] = true; // the timesheet back-office flag doesn't count

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/backoffice-forms/counts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(
            "/api/backoffice-forms/00000000-0000-0000-0000-000000000001/handle", new { note = "x" })).StatusCode);
    }

    [Fact]
    public async Task Order_management_needs_its_own_flag_also_for_admins()
    {
        var factory = _hosts.Base;
        var (client, userId) = await ClientAsync(factory, "Admin");
        factory.Users.AdsolutOrdersEnabled[userId] = true; // the Adsolut orders flag doesn't count

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/order-management/summary")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync(
            "/api/tickets/00000000-0000-0000-0000-000000000001/tdsynnex-orders/00000000-0000-0000-0000-000000000002", null)).StatusCode);

        factory.Users.OrderManagementEnabled[userId] = true;
        Assert.True(await FeatureFlagFilter.IsEnabledAsync(factory.Users, userId, UserFeature.OrderManagement, default));
        Assert.False(await FeatureFlagFilter.IsEnabledAsync(factory.Users, Guid.NewGuid(), UserFeature.OrderManagement, default));
    }

    [Fact]
    public async Task TdSynnex_order_search_gives_zero_hits_without_the_flag()
    {
        // null! data source: an unavailable principal must never reach the DB.
        var src = new TdSynnexOrderSearchSource(null!);
        var plainAgent = new SearchPrincipal(Guid.NewGuid(), "Agent", Array.Empty<Guid>());
        var plainAdmin = new SearchPrincipal(Guid.NewGuid(), "Admin", null);

        Assert.False(src.IsAvailableFor(plainAgent));
        Assert.False(src.IsAvailableFor(plainAdmin)); // the flag is the boundary, admins included
        Assert.False(src.IsAvailableFor(new SearchPrincipal(Guid.NewGuid(), "Customer", null,
            new HashSet<string> { SearchFeature.OrderManagement })));
        var result = await src.SearchAsync(new SearchRequest("I00123", null, 10, 0), plainAgent, default);
        Assert.Empty(result.Hits);
        Assert.Equal(0, result.TotalInGroup);

        Assert.True(src.IsAvailableFor(new SearchPrincipal(Guid.NewGuid(), "Agent", Array.Empty<Guid>(),
            new HashSet<string> { SearchFeature.OrderManagement })));
    }

    // ---- global search: Assets source follows the same flag -----------------

    [Fact]
    public async Task Asset_search_gives_agent_without_flag_zero_hits()
    {
        // null! data source: an unavailable principal must never reach the DB.
        var src = new AssetSearchSource(null!);
        var plainAgent = new SearchPrincipal(Guid.NewGuid(), "Agent", Array.Empty<Guid>());

        Assert.False(src.IsAvailableFor(plainAgent));
        var result = await src.SearchAsync(new SearchRequest("srv", null, 10, 0), plainAgent, default);
        Assert.Empty(result.Hits);
        Assert.Equal(0, result.TotalInGroup);
    }

    [Fact]
    public void Asset_search_is_available_to_flagged_agent_and_admin_only()
    {
        var src = new AssetSearchSource(null!);
        var flaggedAgent = new SearchPrincipal(Guid.NewGuid(), "Agent", Array.Empty<Guid>(),
            new HashSet<string> { SearchFeature.Assets });

        Assert.True(src.IsAvailableFor(flaggedAgent));
        Assert.True(src.IsAvailableFor(new SearchPrincipal(Guid.NewGuid(), "Admin", null)));
        Assert.False(src.IsAvailableFor(new SearchPrincipal(Guid.NewGuid(), "Customer", null)));
    }

    private async Task<(HttpClient Client, Guid UserId)> ClientAsync(
        SecurityBaselineFactory factory, string role)
    {
        var userId = Guid.NewGuid();
        // Handlers are bound (and their services resolved) before the endpoint
        // filter runs, so the host needs a data source — an unreachable one,
        // since a gated request must never reach it.
        var client = await factory.SignedInClientAsync(role, _hosts.UnreachableDb, userId, amr: "pwd");
        return (client, userId);
    }
}
