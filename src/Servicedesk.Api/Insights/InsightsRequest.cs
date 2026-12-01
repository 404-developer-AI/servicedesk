using System.Globalization;
using Servicedesk.Infrastructure.Insights;
using static Servicedesk.Api.Insights.InsightsEndpoints;

namespace Servicedesk.Api.Insights;

/// Query parsing shared by every Insights overview: the period / grouping
/// of <see cref="ReportQuery"/> and the closed-tickets outcome filter.
internal static class InsightsRequest
{
    /// Route kind + optional outcome list → filter. Outcomes only apply to
    /// closed-tickets; absent = all three; unknown tokens are rejected.
    internal static bool TryResolveFilter(
        string kind, string? outcomes, out InsightsTicketFilter filter, out string? error)
    {
        error = null;
        filter = InsightsTicketFilter.NewTickets;
        if (kind == "new-tickets") return true;

        if (string.IsNullOrWhiteSpace(outcomes))
        {
            filter = new InsightsTicketFilter(InsightsMetric.Closed, ClosedOutcomes.All);
            return true;
        }

        var set = ClosedOutcomes.None;
        foreach (var token in outcomes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (token.ToLowerInvariant())
            {
                case "resolved": set |= ClosedOutcomes.Resolved; break;
                case "closed": set |= ClosedOutcomes.Closed; break;
                case "merged": set |= ClosedOutcomes.Merged; break;
                default: error = "Unknown outcome."; return false;
            }
        }
        if (set == ClosedOutcomes.None)
        {
            error = "Select at least one outcome.";
            return false;
        }
        filter = new InsightsTicketFilter(InsightsMetric.Closed, set);
        return true;
    }

    /// Parses + validates the query into a local-date range and grouping.
    /// Presets resolve against the server's local date, never the client's.
    internal static bool TryResolve(
        ReportQuery q, DateOnly today,
        out InsightsRange range, out InsightsGranularity granularity, out string? error)
    {
        range = new InsightsRange(today, today);
        granularity = InsightsGranularity.Day;
        error = null;

        InsightsPeriod period;
        switch ((q.Period ?? "month").Trim().ToLowerInvariant())
        {
            case "today": period = InsightsPeriod.Today; break;
            case "week": period = InsightsPeriod.Week; break;
            case "month": period = InsightsPeriod.Month; break;
            case "year": period = InsightsPeriod.Year; break;
            case "custom": period = InsightsPeriod.Custom; break;
            default: error = "Unknown period."; return false;
        }

        if (period == InsightsPeriod.Custom)
        {
            if (!TryParseDate(q.From, out var from) || !TryParseDate(q.To, out var to))
            {
                error = "A custom period needs 'from' and 'to' as yyyy-MM-dd.";
                return false;
            }
            if (from > to)
            {
                error = "'from' must be on or before 'to'.";
                return false;
            }
            if (from.Year < 2000 || to.Year > today.Year + 1)
            {
                error = "Dates must fall between 2000 and next year.";
                return false;
            }
            range = new InsightsRange(from, to);
        }
        else
        {
            range = InsightsCalendar.ResolvePeriod(period, q.Offset ?? 0, today);
        }

        if (string.IsNullOrWhiteSpace(q.Granularity))
        {
            granularity = InsightsCalendar.DefaultGranularity(range);
        }
        else
        {
            switch (q.Granularity.Trim().ToLowerInvariant())
            {
                case "day": granularity = InsightsGranularity.Day; break;
                case "week": granularity = InsightsGranularity.Week; break;
                case "month": granularity = InsightsGranularity.Month; break;
                case "year": granularity = InsightsGranularity.Year; break;
                default: error = "Unknown granularity."; return false;
            }
        }

        if (InsightsCalendar.CountBuckets(range, granularity) > InsightsCalendar.MaxBuckets)
        {
            error = $"This range has more than {InsightsCalendar.MaxBuckets} {granularity.ToString().ToLowerInvariant()}s — pick a coarser grouping.";
            return false;
        }
        return true;
    }

    internal static bool TryParseDate(string? value, out DateOnly date) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}
