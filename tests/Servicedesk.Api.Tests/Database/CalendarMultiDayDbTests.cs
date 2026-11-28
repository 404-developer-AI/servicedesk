using System.Text.Json.Nodes;
using Dapper;
using Servicedesk.Infrastructure.Calendar;
using Servicedesk.Infrastructure.Forms;
using Xunit;

namespace Servicedesk.Api.Tests.Database;

/// v0.1.68 — multi-day Outlook appointments against a real database: the
/// sync rows are keyed on (form, technician, day), so a second day adds
/// rows next to the first, and dropping it cancels only that day's event.
[Collection(PostgresCollection.Name)]
public sealed class CalendarMultiDayDbTests
{
    private readonly PostgresDatabase _db;

    public CalendarMultiDayDbTests(PostgresDatabase db) => _db = db;

    private async Task<(Guid Form, Guid Ticket, Guid A, Guid B)> SeedAsync()
    {
        var seed = new DbSeed(_db.DataSource);
        var (q, s, p) = await seed.TaxonomyAsync();
        var ticket = await seed.TicketAsync("Two-day intervention", await seed.ContactAsync(), q, s, p);
        var a = await seed.UserAsync("Agent");
        var b = await seed.UserAsync("Agent");
        var form = await new TicketFormRepository(_db.DataSource).CreateAsync(
            ticket, null, $"Planning {Guid.NewGuid():N}", new FormDefinition(), new JsonObject(), "", a, false, default);
        return (form, ticket, a, b);
    }

    private async Task<List<(Guid UserId, int Slot, string Status)>> RowsAsync(Guid form)
    {
        await using var c = await _db.DataSource.OpenConnectionAsync();
        return (await c.QueryAsync<(Guid, int, string)>(
            "SELECT user_id, slot, status FROM ticket_form_calendar_events WHERE form_id = @form ORDER BY slot, user_id",
            new { form })).ToList();
    }

    [PostgresFact]
    public async Task A_second_day_adds_rows_and_dropping_it_cancels_only_that_day()
    {
        var (form, ticket, a, b) = await SeedAsync();
        var repo = new CalendarSyncRepository(_db.DataSource);

        await repo.ApplyPlanAsync(form, ticket, new[]
        {
            new CalendarPlanEntry(a, 0, false), new CalendarPlanEntry(b, 0, false),
            new CalendarPlanEntry(a, 1, false), new CalendarPlanEntry(b, 1, false),
        }, default);
        var rows = await RowsAsync(form);
        Assert.Equal(4, rows.Count);
        Assert.All(rows, r => Assert.Equal(CalendarEventStatus.Pending, r.Status));

        // Day 2 for technician A reached Outlook; then the day is dropped.
        var listed = await repo.ListForFormAsync(form, default);
        var aDay2 = listed.Single(r => r.UserId == a && r.Slot == 1);
        await repo.MarkSyncedAsync(aDay2.Id, new CalendarEventResult("evt-1", null, null, null), 1, "", default);

        await repo.ApplyPlanAsync(form, ticket, new[] { new CalendarPlanEntry(a, 0, false), new CalendarPlanEntry(b, 0, false) }, default);
        rows = await RowsAsync(form);
        Assert.Equal(3, rows.Count); // B's unwritten day 2 is dropped
        Assert.Contains((a, 1, CalendarEventStatus.CancelPending), rows);
        Assert.Equal(2, rows.Count(r => r.Slot == 0 && r.Status == CalendarEventStatus.Pending));
    }
}
