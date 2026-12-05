using Dapper;
using Servicedesk.Domain.Search;
using Servicedesk.Infrastructure.Calendar.Schedules;
using Servicedesk.Infrastructure.Search;
using Xunit;

namespace Servicedesk.Api.Tests.Database;

/// Calendar schedules against the real schema: the search source follows the
/// per-user flag (admins included), and saving a week keeps the Outlook sync
/// rows in line — one live row per assigned upcoming appointment, an agent
/// change cancels the old agent's event, a stale version is a conflict.
[Collection(PostgresCollection.Name)]
public sealed class CalendarScheduleDbTests
{
    private readonly PostgresDatabase _db;

    public CalendarScheduleDbTests(PostgresDatabase db) => _db = db;

    private static readonly IReadOnlySet<string> Flag = new HashSet<string> { SearchFeature.CalendarSchedules };

    // A Monday well in the future, so every appointment is "upcoming".
    private static readonly DateOnly Monday = new(2030, 1, 7);

    private async Task<Guid> TemplateAsync(string name)
    {
        await using var c = await _db.DataSource.OpenConnectionAsync();
        return await c.ExecuteScalarAsync<Guid>(
            "INSERT INTO calendar_schedule_templates (name) VALUES (@name) RETURNING id", new { name });
    }

    private static PlannedAppointment Planned(int day, int hour, Guid? user, Guid? id = null, string title = "Monitoring") =>
        new(id, Monday.AddDays(day), 0, title,
            Monday.AddDays(day).ToDateTime(new TimeOnly(hour, 0), DateTimeKind.Utc),
            Monday.AddDays(day).ToDateTime(new TimeOnly(hour + 2, 0), DateTimeKind.Utc), "<p>Check</p>", user);

    private async Task<List<(Guid? AppointmentId, Guid UserId, string Status)>> EventsAsync(Guid weekId)
    {
        await using var c = await _db.DataSource.OpenConnectionAsync();
        return (await c.QueryAsync<(Guid?, Guid, string)>(
            "SELECT appointment_id, user_id, status FROM calendar_schedule_events WHERE week_id = @weekId", new { weekId })).ToList();
    }

    [PostgresFact]
    public async Task Flag_holder_finds_templates_and_weeks_by_name()
    {
        var token = $"monit{Guid.NewGuid():N}"[..14];
        var templateId = await TemplateAsync($"Duty {token}");
        var user = await new DbSeed(_db.DataSource).UserAsync();
        var created = await new ScheduleWeekRepository(_db.DataSource)
            .CreateAsync(templateId, Monday, $"Week {token}", Array.Empty<PlannedAppointment>(), user, default);
        var weekId = Assert.IsType<ScheduleWeekSaveResult.Saved>(created).Id;

        var source = new CalendarScheduleSearchSource(_db.DataSource);
        var hits = await source.SearchAsync(new SearchRequest(token, null, 20, 0),
            new SearchPrincipal(Guid.NewGuid(), "Agent", Array.Empty<Guid>(), Flag), default);

        Assert.Equal(new[] { templateId.ToString(), weekId.ToString() }.OrderBy(x => x),
            hits.Hits.Select(h => h.EntityId).OrderBy(x => x));
    }

    [PostgresTheory]
    [InlineData("Agent")]
    [InlineData("Admin")]
    public async Task Without_the_flag_nobody_gets_hits(string role)
    {
        var token = $"monit{Guid.NewGuid():N}"[..14];
        await TemplateAsync($"Duty {token}");

        var source = new CalendarScheduleSearchSource(_db.DataSource);
        var principal = new SearchPrincipal(Guid.NewGuid(), role, allowedQueueIds: null);

        Assert.False(source.IsAvailableFor(principal));
        Assert.Empty((await source.SearchAsync(new SearchRequest(token, null, 20, 0), principal, default)).Hits);
    }

    [PostgresFact]
    public async Task Saving_a_week_keeps_the_sync_rows_in_line()
    {
        var seed = new DbSeed(_db.DataSource);
        var (agentA, agentB) = (await seed.UserAsync(), await seed.UserAsync());
        var templateId = await TemplateAsync("Duty");
        var repo = new ScheduleWeekRepository(_db.DataSource);

        // Create: one assigned, one unassigned → one Pending row.
        var weekId = Assert.IsType<ScheduleWeekSaveResult.Saved>(await repo.CreateAsync(templateId, Monday, "Week",
            new[] { Planned(0, 8, agentA), Planned(1, 8, null) }, agentA, default)).Id;
        var appts = await repo.ListAppointmentsAsync(weekId, default);
        var a = appts.Single(x => x.UserId == agentA);
        var b = appts.Single(x => x.UserId is null);
        Assert.Equal(new[] { (a.Id, agentA, "Pending") }, (await EventsAsync(weekId)).Select(e => (e.AppointmentId!.Value, e.UserId, e.Status)));

        // The event reaches Outlook.
        await using (var c = await _db.DataSource.OpenConnectionAsync())
            await c.ExecuteAsync("""
                UPDATE calendar_schedule_events SET status = 'Synced', graph_event_id = 'evt-1', synced_version = 1
                 WHERE appointment_id = @id
                """, new { id = a.Id });

        // A stale version is a conflict and changes nothing.
        Assert.IsType<ScheduleWeekSaveResult.Conflict>(await repo.SaveAsync(weekId, 99, "Week",
            new[] { Planned(0, 8, agentB, a.Id), Planned(1, 8, null, b.Id) }, agentA, default));

        // Agent change on a, b gets an agent: old event cancels, two new rows.
        var version = (await repo.GetAsync(weekId, default))!.Version;
        Assert.IsType<ScheduleWeekSaveResult.Saved>(await repo.SaveAsync(weekId, version, "Week",
            new[] { Planned(0, 8, agentB, a.Id), Planned(1, 8, agentA, b.Id) }, agentA, default));
        var rows = await EventsAsync(weekId);
        Assert.Contains((a.Id, agentA, "CancelPending"), rows.Select(e => (e.AppointmentId!.Value, e.UserId, e.Status)));
        Assert.Contains((a.Id, agentB, "Pending"), rows.Select(e => (e.AppointmentId!.Value, e.UserId, e.Status)));
        Assert.Contains((b.Id, agentA, "Pending"), rows.Select(e => (e.AppointmentId!.Value, e.UserId, e.Status)));

        // Back to agent A: the cancelling row revives, B's unwritten row goes.
        version = (await repo.GetAsync(weekId, default))!.Version;
        await repo.SaveAsync(weekId, version, "Week",
            new[] { Planned(0, 8, agentA, a.Id), Planned(1, 8, agentA, b.Id) }, agentA, default);
        rows = await EventsAsync(weekId);
        Assert.Equal(2, rows.Count);
        Assert.Contains((a.Id, agentA, "Pending"), rows.Select(e => (e.AppointmentId!.Value, e.UserId, e.Status)));

        // Delete: unwritten rows drop, the written one cancels in Outlook.
        await using (var c = await _db.DataSource.OpenConnectionAsync())
            await c.ExecuteAsync("UPDATE calendar_schedule_events SET status = 'Synced' WHERE appointment_id = @id", new { id = a.Id });
        Assert.True(await repo.DeleteAsync(weekId, default));
        await using (var c = await _db.DataSource.OpenConnectionAsync())
        {
            var left = (await c.QueryAsync<string>(
                "SELECT status FROM calendar_schedule_events WHERE graph_event_id = 'evt-1' AND user_id = @agentA AND week_id IS NULL",
                new { agentA })).ToList();
            Assert.Equal(new[] { "CancelPending" }, left);
        }
    }

    [PostgresFact]
    public async Task A_second_plan_of_the_same_template_and_week_is_a_duplicate()
    {
        var templateId = await TemplateAsync("Duty");
        var user = await new DbSeed(_db.DataSource).UserAsync();
        var repo = new ScheduleWeekRepository(_db.DataSource);

        var first = Assert.IsType<ScheduleWeekSaveResult.Saved>(
            await repo.CreateAsync(templateId, Monday, "Week", Array.Empty<PlannedAppointment>(), user, default));
        var second = Assert.IsType<ScheduleWeekSaveResult.Duplicate>(
            await repo.CreateAsync(templateId, Monday, "Week", Array.Empty<PlannedAppointment>(), user, default));
        Assert.Equal(first.Id, second.ExistingId);
    }
}
