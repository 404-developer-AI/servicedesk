using System.Net.Mail;

namespace Servicedesk.Infrastructure.Marketing;

public static class MarketingCategoryKinds
{
    /// Advertising: the recipient can always unsubscribe.
    public const string Marketing = "Marketing";
    /// Notices a customer must get (security warnings): no unsubscribe.
    public const string Service = "Service";
}

public static class MarketingConsentBases
{
    public static readonly IReadOnlyList<string> All = ["Consent", "Customer", "Other"];
}

public static class MarketingOptOutSources
{
    public const string Recipient = "Recipient";
    public const string Agent = "Agent";
    public const string Import = "Import";
}

/// The one rule for a marketing address: trimmed, lower case, a plain
/// address (no display name), at most 254 characters, with a dotted domain.
public static class MarketingEmail
{
    public const int MaxLength = 254;

    public static string? Normalize(string? input)
    {
        var value = (input ?? string.Empty).Trim().ToLowerInvariant();
        if (value.Length is 0 or > MaxLength) return null;
        foreach (var c in value)
            if (char.IsControl(c) || char.IsWhiteSpace(c) || c is '<' or '>' or ',' or ';' or '"') return null;
        if (!MailAddress.TryCreate(value, out var parsed)
            || !string.Equals(parsed.Address, value, StringComparison.OrdinalIgnoreCase)) return null;
        var dot = parsed.Host.LastIndexOf('.');
        return dot > 0 && dot < parsed.Host.Length - 1 ? value : null;
    }

    /// "jan.peeters@example.com" → "j…@example.com" for the public page.
    public static string Mask(string email)
    {
        var at = email.LastIndexOf('@');
        return at <= 0 ? "…" : email[..1] + "…" + email[at..];
    }
}

/// Tag rules of a segment: at least one of Any, every one of All, none of None.
public sealed record MarketingTagRules(Guid[] Any, Guid[] All, Guid[] None)
{
    public static readonly MarketingTagRules Everyone = new([], [], []);
    public bool IsEmpty => Any.Length + All.Length + None.Length == 0;

    /// Only who got this mailing and did nothing with it: no click, answer or
    /// request. Opens don't count, they are too uncertain.
    public Guid? ResendOf { get; init; }
}

public sealed record MarketingCategory(Guid Id, string Name, string Description, string Kind, bool IsActive);

public sealed record MarketingTag(Guid Id, string Name, int AddressCount, int SegmentCount);

public sealed record MarketingSegment(
    Guid Id, string Name, string Description, Guid[] AnyTagIds, Guid[] AllTagIds, Guid[] NoneTagIds, int AddressCount);

/// How many addresses of an audience may get a mail of one category now.
public sealed record MarketingCategoryReach(Guid CategoryId, string Name, string Kind, int Reachable);

public sealed record MarketingReach(int Total, int Blocked, IReadOnlyList<MarketingCategoryReach> Categories);

public sealed class MarketingSubscriber
{
    public Guid Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string CompanyName { get; set; } = string.Empty;
    public string ConsentBasis { get; set; } = string.Empty;
    public string ConsentNote { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
    public Guid[] TagIds { get; set; } = [];
    public bool OptedOutOfAll { get; set; }
    public Guid[] OptedOutCategoryIds { get; set; } = [];
    public string? BlockedReason { get; set; }
}

public sealed record MarketingSubscriberInput(
    string Email, string FirstName, string LastName, string CompanyName,
    string ConsentBasis, string ConsentNote, IReadOnlyList<Guid> TagIds);

public sealed record MarketingSubscriberQuery(
    string? Search, MarketingTagRules Rules, string Status, int Page, int PageSize);

public static class MarketingSubscriberStatuses
{
    public const string All = "all";
    public const string OptedOut = "optedout";
    public const string Blocked = "blocked";
}

/// One address with its opt-outs and block, whether or not it is (still) on
/// the list: opt-outs outlive a deleted address.
public sealed class MarketingExclusion
{
    public string Email { get; set; } = string.Empty;
    public bool OptedOutOfAll { get; set; }
    public Guid[] OptedOutCategoryIds { get; set; } = [];
    public string? BlockedReason { get; set; }
    public string? BlockedNote { get; set; }
    public DateTime LastChangeUtc { get; set; }
    public bool OnList { get; set; }
}

/// The recipient's choice on the preferences page.
public sealed record MarketingPreferences(
    string Email, bool OptedOutOfAll, IReadOnlyList<Guid> OptedOutCategoryIds);
