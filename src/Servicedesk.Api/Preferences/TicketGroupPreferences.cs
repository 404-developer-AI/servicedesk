using System.Text.Json;
using System.Text.RegularExpressions;

namespace Servicedesk.Api.Preferences;

/// Per-agent start state of the group bars in the ticket list (Profile →
/// Ticket list groups). One JSON document under one user_preferences key:
/// the general default, the "red dot on a collapsed group with New/Open
/// tickets" switch, and per-view overrides keyed by the list's group key.
///
/// Group keys are what the list uses: the float buckets, "__null__" for the
/// empty group (e.g. Unassigned), "__me__" for the signed-in agent's own
/// assignee group, or a taxonomy / user GUID. Free-text keys (company name
/// grouping) are not offered and simply follow the default.
public static partial class TicketGroupPreferences
{
    public const string PreferenceKey = "tickets:group-collapse";
    public const string Expanded = "expanded";
    public const string Collapsed = "collapsed";

    public const int MaxViews = 100;
    public const int MaxGroupsPerView = 300;

    private static readonly HashSet<string> TokenKeys = new(StringComparer.Ordinal)
    {
        "__float__", "__float_callback__", "__float_research__", "__me__", "__null__",
    };

    /// Factory state: every group expanded, red dot on.
    public static TicketGroupPreference Default => new(false, true, new Dictionary<string, Dictionary<string, string>>());

    /// Strict check for a write. Returns null when the payload is invalid
    /// (unknown mode, bad group key, a non-GUID view id or too many entries)
    /// so the write is rejected; otherwise the canonical document.
    public static TicketGroupPreference? Normalize(TicketGroupPreference? req)
    {
        if (req is null) return null;
        var views = req.Views ?? new Dictionary<string, Dictionary<string, string>>();
        if (views.Count > MaxViews) return null;

        var clean = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var (rawViewId, groups) in views)
        {
            if (!Guid.TryParse(rawViewId, out var viewId)) return null;
            if (groups is null) continue;
            if (groups.Count > MaxGroupsPerView) return null;

            var cleanGroups = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (rawKey, mode) in groups)
            {
                var key = NormalizeGroupKey(rawKey);
                if (key is null) return null;
                if (mode != Expanded && mode != Collapsed) return null;
                cleanGroups[key] = mode;
            }
            // A view without overrides is the same as no entry.
            if (cleanGroups.Count > 0) clean[viewId.ToString()] = cleanGroups;
        }
        return new TicketGroupPreference(req.CollapsedByDefault, req.OpenDot, clean);
    }

    /// Lenient read: a missing or hand-edited row never 500s the ticket list.
    /// Malformed JSON falls back to the factory state.
    public static TicketGroupPreference Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Default;
        try
        {
            var doc = JsonSerializer.Deserialize<TicketGroupPreference>(raw, JsonOptions);
            return Normalize(doc) ?? Default;
        }
        catch (JsonException)
        {
            return Default;
        }
    }

    public static string Serialize(TicketGroupPreference pref) => JsonSerializer.Serialize(pref, JsonOptions);

    /// View ids the document refers to — each is access-checked on write.
    public static IEnumerable<Guid> ViewIds(TicketGroupPreference pref) =>
        pref.Views.Keys.Select(Guid.Parse);

    private static string? NormalizeGroupKey(string? key)
    {
        if (string.IsNullOrEmpty(key) || key.Length > 64) return null;
        if (TokenKeys.Contains(key)) return key;
        return Guid.TryParse(key, out var g) && GuidShape().IsMatch(key) ? g.ToString() : null;
    }

    // Only the canonical 8-4-4-4-12 form: Guid.TryParse also takes braces and
    // the 32-digit form, which the list never produces.
    [GeneratedRegex("^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$")]
    private static partial Regex GuidShape();

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
}

public sealed record TicketGroupPreference(
    bool CollapsedByDefault,
    bool OpenDot,
    Dictionary<string, Dictionary<string, string>> Views);
