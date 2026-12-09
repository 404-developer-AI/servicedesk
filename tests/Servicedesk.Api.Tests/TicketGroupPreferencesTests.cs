using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Servicedesk.Api.Preferences;
using Servicedesk.Api.Tests.TestInfrastructure;
using Servicedesk.Infrastructure.Access;
using Servicedesk.Infrastructure.Preferences;
using Xunit;

namespace Servicedesk.Api.Tests;

/// Profile → Ticket list groups: the document is validated strictly on write,
/// read leniently, stored under the caller's own key, and a view's choices
/// are only saved for a view the caller can open.
public sealed class TicketGroupPreferencesTests : IClassFixture<SharedHostFixture>
{
    private static readonly Guid AllowedView = Guid.Parse("e2000000-0000-0000-0000-000000000001");
    private static readonly Guid OtherView = Guid.Parse("e2000000-0000-0000-0000-000000000002");
    private static readonly MemoryPreferenceStore Store = new();

    private readonly SharedHostFixture _hosts;

    public TicketGroupPreferencesTests(SharedHostFixture hosts)
    {
        _hosts = hosts;
        _hosts.Reset();
        Store.Values.Clear();
    }

    // ---- document rules ------------------------------------------------------

    [Fact]
    public void Missing_or_malformed_row_reads_as_all_expanded_with_the_red_dot_on()
    {
        foreach (var raw in new[] { null, "", "not json", "{\"views\":{\"nope\":{}}}" })
        {
            var pref = TicketGroupPreferences.Parse(raw);
            Assert.False(pref.CollapsedByDefault);
            Assert.True(pref.OpenDot);
            Assert.Empty(pref.Views);
        }
    }

    [Theory]
    [InlineData("__float__", "collapsed", true)]
    [InlineData("__me__", "expanded", true)]
    [InlineData("__null__", "collapsed", true)]
    [InlineData("e2000000-0000-0000-0000-0000000000aa", "collapsed", true)]
    [InlineData("__float__", "hidden", false)]
    [InlineData("Some Company", "collapsed", false)]
    [InlineData("{e2000000-0000-0000-0000-0000000000aa}", "collapsed", false)]
    public void Only_known_group_keys_and_modes_are_accepted(string key, string mode, bool valid)
    {
        var req = new TicketGroupPreference(false, true, new()
        {
            [AllowedView.ToString()] = new() { [key] = mode },
        });
        Assert.Equal(valid, TicketGroupPreferences.Normalize(req) is not null);
    }

    [Fact]
    public void A_view_without_overrides_is_dropped()
    {
        var req = new TicketGroupPreference(true, false, new() { [AllowedView.ToString()] = new() });
        var clean = TicketGroupPreferences.Normalize(req)!;
        Assert.Empty(clean.Views);
        Assert.True(clean.CollapsedByDefault);
        Assert.False(clean.OpenDot);
    }

    // ---- endpoints -----------------------------------------------------------

    [Fact]
    public async Task Saving_stores_the_document_under_the_callers_own_key()
    {
        var (client, userId) = await AgentAsync();

        var res = await client.PutAsJsonAsync("/api/preferences/ticket-groups", new
        {
            collapsedByDefault = true,
            openDot = false,
            views = new Dictionary<string, Dictionary<string, string>>
            {
                [AllowedView.ToString()] = new() { ["__float__"] = "expanded" },
            },
        });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var entry = Assert.Single(Store.Values);
        Assert.Equal((userId, TicketGroupPreferences.PreferenceKey), entry.Key);

        var read = await client.GetFromJsonAsync<TicketGroupPreference>("/api/preferences/ticket-groups");
        Assert.True(read!.CollapsedByDefault);
        Assert.False(read.OpenDot);
        Assert.Equal("expanded", read.Views[AllowedView.ToString()]["__float__"]);
    }

    [Fact]
    public async Task A_view_the_caller_cannot_open_is_refused_and_nothing_is_stored()
    {
        var (client, _) = await AgentAsync();

        var res = await client.PutAsJsonAsync("/api/preferences/ticket-groups", new
        {
            collapsedByDefault = false,
            openDot = true,
            views = new Dictionary<string, Dictionary<string, string>>
            {
                [OtherView.ToString()] = new() { ["__float__"] = "collapsed" },
            },
        });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Empty(Store.Values);
    }

    [Fact]
    public async Task An_invalid_mode_is_refused()
    {
        var (client, _) = await AgentAsync();

        var res = await client.PutAsJsonAsync("/api/preferences/ticket-groups", new
        {
            collapsedByDefault = false,
            openDot = true,
            views = new Dictionary<string, Dictionary<string, string>>
            {
                [AllowedView.ToString()] = new() { ["__float__"] = "maybe" },
            },
        });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Empty(Store.Values);
    }

    // ---- plumbing ------------------------------------------------------------

    private async Task<(HttpClient Client, Guid UserId)> AgentAsync()
    {
        var userId = Guid.NewGuid();
        var host = _hosts.Host("ticket-group-preferences-fakes", b => b.ConfigureServices(services =>
        {
            services.RemoveAll<IUserPreferenceStore>();
            services.AddSingleton<IUserPreferenceStore>(Store);
            services.RemoveAll<IViewAccessService>();
            services.AddSingleton(Fake<IViewAccessService>.Create((m, a) => m.Name == nameof(IViewAccessService.HasViewAccessAsync)
                ? Task.FromResult((Guid)a![2]! == AllowedView)
                : throw new InvalidOperationException("Unexpected: " + m.Name)));
        }));
        return (await _hosts.Base.SignedInClientAsync("Agent", host, userId), userId);
    }
}
