using System.Text;
using Servicedesk.Api.Insights;
using Servicedesk.Infrastructure.Insights;
using Servicedesk.Infrastructure.Insights.CustomerHours;
using Xunit;

namespace Servicedesk.Api.Tests;

/// Pure parts of Insights → Customer hours: query parsing, the chart fold
/// and the CSV cell rules.
public sealed class CustomerHoursTests
{
    [Theory]
    [InlineData(null, null, CustomerHoursCompanySort.Total, true)]
    [InlineData("name", null, CustomerHoursCompanySort.Name, false)]
    [InlineData("name", "desc", CustomerHoursCompanySort.Name, true)]
    [InlineData("uninvoiced", "asc", CustomerHoursCompanySort.Uninvoiced, false)]
    [InlineData("LAST", null, CustomerHoursCompanySort.Last, true)]
    public void Company_sort_parses_with_sensible_default_directions(
        string? sort, string? dir, CustomerHoursCompanySort key, bool descending)
    {
        Assert.True(CustomerHoursEndpoints.TryCompanySort(sort, dir, out var order));
        Assert.Equal((key, descending), (order.Key, order.Descending));
    }

    [Fact]
    public void Company_sort_on_a_task_carries_the_task_id()
    {
        var id = Guid.NewGuid();
        Assert.True(CustomerHoursEndpoints.TryCompanySort($"task:{id}", null, out var order));
        Assert.Equal((CustomerHoursCompanySort.Task, (Guid?)id), (order.Key, order.TaskId));
    }

    [Theory]
    [InlineData("task:not-a-guid", null)]
    [InlineData("company_id; DROP TABLE users", null)]
    [InlineData("total", "sideways")]
    public void Unknown_sorts_are_rejected(string sort, string? dir)
    {
        Assert.False(CustomerHoursEndpoints.TryCompanySort(sort, dir, out _));
        Assert.False(CustomerHoursEndpoints.TryTicketSort(sort, dir, out _));
    }

    [Fact]
    public void Assemble_folds_cells_into_task_totals_and_buckets()
    {
        var a = new CustomerHoursTask(Guid.NewGuid(), "Support", false, 0);
        var b = new CustomerHoursTask(Guid.NewGuid(), "Project", false, 1);
        var buckets = InsightsCalendar.BuildBuckets(
            new InsightsRange(new DateOnly(2031, 3, 1), new DateOnly(2031, 3, 3)), InsightsGranularity.Day);
        var cells = new[]
        {
            new CustomerHoursService.CellRow { TaskId = a.Id, Bucket = 1, Minutes = 60 },
            new CustomerHoursService.CellRow { TaskId = a.Id, Bucket = 3, Minutes = 15 },
            new CustomerHoursService.CellRow { TaskId = b.Id, Bucket = 3, Minutes = 30 },
            new CustomerHoursService.CellRow { TaskId = Guid.NewGuid(), Bucket = 2, Minutes = 999 }, // unknown task
        };

        var (totals, rows) = CustomerHoursService.Assemble([a, b], buckets, cells);

        Assert.Equal(new[] { 75, 30 }, totals);
        Assert.Equal(new[] { 60, 0 }, rows[0].Minutes);
        Assert.Equal(new[] { 0, 0 }, rows[1].Minutes);
        Assert.Equal(new[] { 15, 30 }, rows[2].Minutes);
    }

    [Theory]
    [InlineData("Example Bakery", "Example Bakery")]
    [InlineData("=HYPERLINK(\"http://example.test\")", "\"'=HYPERLINK(\"\"http://example.test\"\")\"")]
    [InlineData("+32 000", "'+32 000")]
    [InlineData("-1", "'-1")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("a, b", "\"a, b\"")]
    public void Csv_text_cells_are_quoted_and_neutralised(string input, string expected)
    {
        Assert.Equal(expected, CustomerHoursCsv.Text(input));
    }

    [Fact]
    public void Companies_csv_has_one_column_per_task_and_decimal_hours()
    {
        var task = new CustomerHoursTask(Guid.NewGuid(), "Support", false, 0);
        var row = new CustomerHoursCompanyRow(
            Guid.NewGuid(), "Example Bakery", "EB01", true, 90, 30, 2, 1, new DateOnly(2031, 3, 20),
            new Dictionary<Guid, int> { [task.Id] = 90 });

        var text = Encoding.UTF8.GetString(CustomerHoursCsv.Companies([row], [task])).TrimStart('﻿');
        var lines = text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("sep=,", lines[0]);
        Assert.EndsWith(",Support (hours)", lines[1]);
        Assert.Equal("Example Bakery,EB01,1.5,90,0.5,2,1,2031-03-20,1.5", lines[2]);
    }
}
