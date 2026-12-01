using System.Globalization;
using System.Text;
using Servicedesk.Infrastructure.Insights.CustomerHours;

namespace Servicedesk.Api.Insights;

/// CSV exports of Insights → Customer hours. Text cells are quoted when
/// needed and neutralised against spreadsheet formula injection (a leading
/// = + - @ tab or CR gets an apostrophe) — company names, subjects and entry
/// descriptions are user-typed.
internal static class CustomerHoursCsv
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static byte[] Companies(
        IReadOnlyList<CustomerHoursCompanyRow> rows, IReadOnlyList<CustomerHoursTask> tasks)
    {
        var sb = Start();
        sb.Append("company,code,hours,minutes,not_invoiced_hours,tickets,agents,last_entry");
        foreach (var t in tasks) sb.Append(',').Append(Text(t.Name + " (hours)"));
        sb.AppendLine();
        foreach (var r in rows)
        {
            sb.Append(Text(r.Name ?? "No company")).Append(',')
              .Append(Text(r.Code ?? "")).Append(',')
              .Append(Hours(r.Minutes)).Append(',')
              .Append(r.Minutes.ToString(Inv)).Append(',')
              .Append(Hours(r.UninvoicedMinutes)).Append(',')
              .Append(r.Tickets.ToString(Inv)).Append(',')
              .Append(r.Agents.ToString(Inv)).Append(',')
              .Append(r.LastEntryDate.ToString("yyyy-MM-dd", Inv));
            foreach (var t in tasks)
                sb.Append(',').Append(Hours(r.TaskMinutes.TryGetValue(t.Id, out var m) ? m : 0));
            sb.AppendLine();
        }
        return Finish(sb);
    }

    public static byte[] Entries(IReadOnlyList<CustomerHoursEntry> rows)
    {
        var sb = Start();
        sb.AppendLine("date,start,end,minutes,hours,agent,task,ticket,subject,company,code,invoiced,description");
        foreach (var e in rows)
        {
            sb.Append(e.Date.ToString("yyyy-MM-dd", Inv)).Append(',')
              .Append(Clock(e.StartMinutes)).Append(',')
              .Append(Clock(e.EndMinutes)).Append(',')
              .Append(e.Minutes.ToString(Inv)).Append(',')
              .Append(Hours(e.Minutes)).Append(',')
              .Append(Text(e.AgentName)).Append(',')
              .Append(Text(e.TaskName)).Append(',')
              .Append(e.TicketNumber.ToString(Inv)).Append(',')
              .Append(Text(e.TicketSubject)).Append(',')
              .Append(Text(e.CompanyName ?? "")).Append(',')
              .Append(Text(e.CompanyCode ?? "")).Append(',')
              .Append(e.Invoiced ? "yes" : "no").Append(',')
              .Append(Text(e.Description))
              .AppendLine();
        }
        return Finish(sb);
    }

    private static StringBuilder Start()
    {
        var sb = new StringBuilder();
        // Excel honours "sep=" regardless of the locale's list separator
        // (Belgian Excel defaults to ';'), so the file opens in columns.
        sb.AppendLine("sep=,");
        return sb;
    }

    private static byte[] Finish(StringBuilder sb) =>
        Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();

    private static string Hours(int minutes) => (minutes / 60.0).ToString("0.##", Inv);

    private static string Clock(int minutes) => $"{minutes / 60:D2}:{minutes % 60:D2}";

    internal static string Text(string value)
    {
        var s = value.Length > 0 && "=+-@\t\r".Contains(value[0]) ? "'" + value : value;
        return s.IndexOfAny([',', '"', '\n', '\r']) < 0 ? s : "\"" + s.Replace("\"", "\"\"") + "\"";
    }
}
