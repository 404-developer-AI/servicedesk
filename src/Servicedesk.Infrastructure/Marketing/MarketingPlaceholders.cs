using System.Text.RegularExpressions;

namespace Servicedesk.Infrastructure.Marketing;

/// Who a mail is written to. Only these fields can be used in a mail.
public sealed record MarketingRecipient(string Email, string FirstName, string LastName, string CompanyName)
{
    public static readonly MarketingRecipient Sample = new("ann@example.com", "Ann", "Example", "Example BV");
    public static readonly MarketingRecipient Nameless = new("info@example.com", "", "", "");
}

/// <c>{{first_name}}</c>, or <c>{{first_name|customer}}</c> with a text for
/// addresses where the field is empty.
public static partial class MarketingPlaceholders
{
    public static string Fill(string text, MarketingRecipient r)
        => Pattern().Replace(text, m => Value(m.Groups[1].Value, r) switch
        {
            null => m.Value,
            "" => m.Groups[2].Value.Trim(),
            var value => value,
        });

    /// Placeholders that leave a gap when the field of an address is empty.
    public static IReadOnlyList<string> WithoutFallback(string text)
        => Pattern().Matches(text)
            .Where(m => m.Groups[2].Value.Trim().Length == 0 && Value(m.Groups[1].Value, MarketingRecipient.Nameless) is "")
            .Select(m => m.Groups[1].Value).Distinct().ToList();

    /// True when braces would reach the recipient as typed.
    public static bool HasUnknown(string text) => Fill(text, MarketingRecipient.Sample).Contains("{{", StringComparison.Ordinal);

    private static string? Value(string name, MarketingRecipient r) => name switch
    {
        "first_name" => r.FirstName,
        "last_name" => r.LastName,
        "company" => r.CompanyName,
        "email" => r.Email,
        _ => null,
    };

    [GeneratedRegex(@"\{\{\s*([a-z_]+)\s*(?:\|([^{}]*))?\}\}")]
    private static partial Regex Pattern();
}
