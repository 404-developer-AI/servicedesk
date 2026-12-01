using Dapper;
using Servicedesk.Infrastructure.Insights;
using Servicedesk.Infrastructure.Insights.CustomerHours;
using Xunit;

namespace Servicedesk.Api.Tests.Database;

/// Real-SQL figures for Insights → Customer hours: only ticket-bound time on
/// live tickets of non-absence tasks in the period counts, per the ticket's
/// company (no company = its own row), and every filter narrows all figures.
/// The data lives in March 2031 on this test's own tasks, and every query is
/// narrowed to those tasks, so rows of other tests never count.
[Collection(PostgresCollection.Name)]
public sealed class CustomerHoursDbTests
{
    private static readonly InsightsRange March = new(new DateOnly(2031, 3, 1), new DateOnly(2031, 3, 31));
    private static readonly InsightsClock Clock = new(TimeZoneInfo.Utc, new DateOnly(2031, 3, 31));

    private readonly PostgresDatabase _db;

    public CustomerHoursDbTests(PostgresDatabase db) => _db = db;

    private sealed record World(
        Guid TaskA, Guid TaskB, Guid Absence, Guid Company1, Guid Company2,
        Guid Ticket1, Guid Ticket2, Guid Ticket3, Guid NoCompanyTicket, Guid AgentOne, Guid AgentTwo,
        string Company2Name)
    {
        public CustomerHoursFilter Filter(Guid? agent = null, CompanyScope? company = null, params Guid[] tasks) =>
            new(March, tasks.Length > 0 ? tasks : [TaskA, TaskB, Absence], agent, company);
    }

    private async Task<World> SeedAsync()
    {
        var seed = new DbSeed(_db.DataSource);
        var (queue, status, priority) = await seed.TaxonomyAsync();
        var contact = await seed.ContactAsync();
        var company1 = await seed.CompanyAsync("Example Bakery");
        var company2 = await seed.CompanyAsync("Example Garage");
        var t1 = await seed.TicketAsync("Printer offline", contact, queue, status, priority, company1);
        var t2 = await seed.TicketAsync("New laptop", contact, queue, status, priority, company1);
        var t3 = await seed.TicketAsync("Mailbox full", contact, queue, status, priority, company2);
        var t4 = await seed.TicketAsync("Unknown caller", contact, queue, status, priority);
        var deleted = await seed.TicketAsync("Deleted ticket", contact, queue, status, priority, company1, isDeleted: true);
        var one = await seed.UserAsync();
        var two = await seed.UserAsync();

        await using var c = await _db.DataSource.OpenConnectionAsync();
        var tag = Guid.NewGuid().ToString("N")[..8];
        async Task<Guid> NewTask(string name, bool absence) => await c.ExecuteScalarAsync<Guid>(
            "INSERT INTO timesheet_tasks (name, requires_ticket, is_absence) VALUES (@name, FALSE, @absence) RETURNING id",
            new { name = $"{name} {tag}", absence });
        var a = await NewTask("Support", false);
        var b = await NewTask("Project work", false);
        var absence = await NewTask("Leave", true);

        async Task Entry(Guid user, Guid task, Guid? ticket, string date, int minutes, bool invoiced = false)
        {
            await c.ExecuteAsync("""
                INSERT INTO timesheet_entries (user_id, entry_date, start_minutes, end_minutes, minutes,
                                               task_id, ticket_id, description, invoiced)
                VALUES (@user, @date::date, 0, @minutes, @minutes, @task, @ticket, 'Example work', @invoiced)
                """, new { user, task, ticket, date, minutes, invoiced });
        }

        await Entry(one, a, t1, "2031-03-03", 60);
        await Entry(two, b, t1, "2031-03-10", 30, invoiced: true);
        await Entry(one, a, t2, "2031-03-20", 45);
        await Entry(two, a, t3, "2031-03-05", 120);
        await Entry(one, b, t4, "2031-03-06", 15);
        // Never counted in March: deleted ticket, absence task, no ticket, outside the period.
        await Entry(one, a, deleted, "2031-03-04", 600);
        await Entry(one, absence, t1, "2031-03-04", 480);
        await Entry(one, a, null, "2031-03-04", 200);
        await Entry(one, a, t1, "2031-04-01", 999);
        await Entry(one, a, t1, "2031-01-15", 10);

        var name2 = await c.ExecuteScalarAsync<string>("SELECT name FROM companies WHERE id = @company2", new { company2 });
        return new World(a, b, absence, company1, company2, t1, t2, t3, t4, one, two, name2!);
    }

    [PostgresFact]
    public async Task Summary_counts_ticket_time_per_task_and_leaves_the_rest_out()
    {
        var w = await SeedAsync();
        var svc = new CustomerHoursService(_db.DataSource);

        var s = await svc.GetSummaryAsync(w.Filter(), InsightsGranularity.Week, Clock);

        Assert.Equal(270, s.Totals.Minutes);
        Assert.Equal(240, s.Totals.UninvoicedMinutes);
        Assert.Equal(2, s.Totals.Companies);
        Assert.Equal(4, s.Totals.Tickets);
        Assert.Equal(2, s.Totals.Agents);
        Assert.Equal(15, s.Totals.NoCompanyMinutes);
        Assert.DoesNotContain(s.Tasks, t => t.Id == w.Absence);
        Assert.Equal(225, s.TaskMinutes[s.Tasks.ToList().FindIndex(t => t.Id == w.TaskA)]);
        Assert.Equal(45, s.TaskMinutes[s.Tasks.ToList().FindIndex(t => t.Id == w.TaskB)]);
        Assert.Equal(270, s.Buckets.Sum(b => b.Minutes.Sum()));
        Assert.Equal(w.Company1, s.TopCompany?.Id);
        Assert.Equal(135, s.TopCompany?.Minutes);
        Assert.Equal(new[] { 120, 150 }, s.Agents.Select(x => x.Minutes).Order().ToArray());

        var onlyTwo = await svc.GetSummaryAsync(w.Filter(agent: w.AgentTwo), InsightsGranularity.Day, Clock);
        Assert.Equal(150, onlyTwo.Totals.Minutes);

        var onlyB = await svc.GetSummaryAsync(w.Filter(tasks: w.TaskB), InsightsGranularity.Day, Clock);
        Assert.Equal(45, onlyB.Totals.Minutes);
    }

    [PostgresFact]
    public async Task Companies_are_sorted_searchable_and_include_a_no_company_row()
    {
        var w = await SeedAsync();
        var svc = new CustomerHoursService(_db.DataSource);
        var byTotal = new CustomerHoursSort<CustomerHoursCompanySort>(CustomerHoursCompanySort.Total, true);

        var page = await svc.ListCompaniesAsync(w.Filter(), null, byTotal, 0, 25);

        Assert.Equal(3, page.Total);
        Assert.Equal(new Guid?[] { w.Company1, w.Company2, null }, page.Items.Select(r => r.Id).ToArray());
        var first = page.Items[0];
        Assert.Equal((135, 105, 2, 2), (first.Minutes, first.UninvoicedMinutes, first.Tickets, first.Agents));
        Assert.Equal(new DateOnly(2031, 3, 20), first.LastEntryDate);
        Assert.Equal(105, first.TaskMinutes[w.TaskA]);
        Assert.Equal(30, first.TaskMinutes[w.TaskB]);

        var byTaskB = new CustomerHoursSort<CustomerHoursCompanySort>(CustomerHoursCompanySort.Task, true, w.TaskB);
        var sortedOnB = await svc.ListCompaniesAsync(w.Filter(), null, byTaskB, 0, 25);
        Assert.Equal(w.Company1, sortedOnB.Items[0].Id); // 30 min of B, then the no-company row with 15
        Assert.Null(sortedOnB.Items[1].Id);

        var found = await svc.ListCompaniesAsync(w.Filter(), w.Company2Name[..12] + "%_", byTotal, 0, 25);
        Assert.Equal(0, found.Total); // LIKE metacharacters are literal

        var search = await svc.ListCompaniesAsync(w.Filter(), w.Company2Name, byTotal, 0, 25);
        Assert.Equal(w.Company2, Assert.Single(search.Items).Id);

        var secondPage = await svc.ListCompaniesAsync(w.Filter(), null, byTotal, 1, 1);
        Assert.Equal(3, secondPage.Total);
        Assert.Equal(w.Company2, Assert.Single(secondPage.Items).Id);
    }

    [PostgresFact]
    public async Task Company_detail_lists_its_tickets_and_entries()
    {
        var w = await SeedAsync();
        var svc = new CustomerHoursService(_db.DataSource);
        var byTotal = new CustomerHoursSort<CustomerHoursTicketSort>(CustomerHoursTicketSort.Total, true);

        var company1 = w.Filter(company: new CompanyScope(w.Company1));
        var summary = await svc.GetSummaryAsync(company1, InsightsGranularity.Day, Clock);
        Assert.Equal(135, summary.Totals.Minutes);

        var tickets = await svc.ListTicketsAsync(company1, null, byTotal, 0, 25);
        Assert.Equal(new[] { w.Ticket1, w.Ticket2 }, tickets.Items.Select(t => t.Id).ToArray());
        var t1 = tickets.Items[0];
        Assert.Equal(90, t1.Minutes);
        Assert.Equal(60, t1.UninvoicedMinutes);
        Assert.Equal(60 + 30 + 999 + 10, t1.AllTimeMinutes); // every date, absence left out
        Assert.Equal(2, t1.Agents.Count);

        var none = await svc.ListTicketsAsync(w.Filter(company: new CompanyScope(null)), null, byTotal, 0, 25);
        Assert.Equal(w.NoCompanyTicket, Assert.Single(none.Items).Id);

        var entries = await svc.ListEntriesAsync(w.Filter(), w.Ticket1, 0, 50);
        Assert.Equal(2, entries.Total);
        Assert.Equal(new[] { new DateOnly(2031, 3, 10), new DateOnly(2031, 3, 3) }, entries.Items.Select(e => e.Date).ToArray());

        var all = await svc.ListEntriesAsync(company1, null, 0, 50);
        Assert.Equal(3, all.Total);
        Assert.All(all.Items, e => Assert.NotNull(e.CompanyName));
    }
}
