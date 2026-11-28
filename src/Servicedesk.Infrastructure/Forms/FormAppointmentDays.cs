using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Servicedesk.Infrastructure.Forms;

/// v0.1.69 — the "Extra days" field type: further days of a multi-day Outlook
/// appointment, added by the agent in the fill dialog ("+ Add a day"). The
/// first day is the template's start + end fields; each extra day has its own
/// start and duration. The field's <c>maxRows</c> (1–4) caps how many extra
/// days a form may hold. Stored as <c>[{"start": "…Z", "minutes": 480}]</c>.
/// One home for the parse, store, display and read rules of the type.
public static class FormAppointmentDays
{
    /// The parsed answer: the extra days in the order the agent added them.
    public sealed record Value(IReadOnlyList<(DateTimeOffset Start, int Minutes)> Days) : FormAnswerValidator.ParsedValue;

    /// Template normalization: how many extra days the field allows.
    public static int ClampMax(int? maxRows) => Math.Clamp(maxRows ?? FormLimits.AppointmentDaysMax, 1, FormLimits.AppointmentDaysMax);

    /// Client payload <c>[{"start", "minutes"}]</c> → value; null for none.
    public static Value? Parse(FormField f, JsonNode node, Func<string, Exception> bad)
    {
        if (node is not JsonArray arr) throw bad("expected a list of days.");
        var days = new List<(DateTimeOffset, int)>();
        foreach (var item in arr)
        {
            var n = days.Count + 2;
            if (item is not JsonObject o) throw bad("invalid day.");
            var start = o["start"] is JsonValue sv && sv.GetValueKind() == JsonValueKind.String
                        && DateTimeOffset.TryParse(sv.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt)
                ? dt.ToUniversalTime() : (DateTimeOffset?)null;
            var minutes = o["minutes"] is { } mn && FormAnswerValidator.TryReadDecimal(mn, out var md) && md == decimal.Truncate(md)
                          && md is > 0 and <= FormLimits.DurationMaxMinutes
                ? (int)md : (int?)null;
            if (start is null || minutes is null) throw bad($"day {n} needs a start and a duration.");
            days.Add((start.Value, minutes.Value));
        }
        if (days.Count > ClampMax(f.MaxRows)) throw bad($"at most {ClampMax(f.MaxRows) + 1} days in total.");
        return days.Count == 0 ? null : new Value(days);
    }

    public static JsonNode ToJson(Value v) => new JsonArray(v.Days.Select(d => (JsonNode?)new JsonObject
    {
        ["start"] = d.Start.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
        ["minutes"] = d.Minutes,
    }).ToArray());

    /// The stored days as UTC start/end pairs; malformed entries are skipped.
    public static IReadOnlyList<(DateTime Start, DateTime End)> Read(JsonNode? v)
    {
        var list = new List<(DateTime, DateTime)>();
        if (v is not JsonArray arr) return list;
        foreach (var o in arr.OfType<JsonObject>())
        {
            if (FormRenderer.ReadUtc(o["start"]) is { } start && o["minutes"] is { } mn
                && FormAnswerValidator.TryReadDecimal(mn, out var m) && m > 0)
                list.Add((start, start.AddMinutes((double)m)));
        }
        return list;
    }

    /// Note / search text: "Day 2: 03/12/2026 - 09:00 (4:00); Day 3: …".
    public static string Display(JsonNode v, Func<DateTimeOffset, string> formatDateTime)
        => string.Join("; ", Read(v).Select((d, i) =>
        {
            var m = (int)(d.End - d.Start).TotalMinutes;
            return $"Day {i + 2}: {formatDateTime(new DateTimeOffset(d.Start, TimeSpan.Zero))} ({m / 60}:{m % 60:00})";
        }));
}
