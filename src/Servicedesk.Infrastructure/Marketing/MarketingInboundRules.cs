using System.Text.RegularExpressions;
using Servicedesk.Infrastructure.Mail.Graph;

namespace Servicedesk.Infrastructure.Marketing;

/// A delivery report (RFC 3464): what happened to a mail we sent.
public sealed record MarketingDeliveryReport(string Action, string Status, string Recipient, IReadOnlyList<string> MessageIds)
{
    public bool Failed => Action == "failed";

    /// Codes Microsoft 365 uses for us as a sender (blocked for spam, over a
    /// daily limit). They look like address errors (5.1.x) but are not: an
    /// address must never be blocked for them.
    private static readonly HashSet<string> SenderCodes =
        ["5.1.8", "5.1.90", "5.7.232", "5.7.233", "5.7.236", "5.7.501", "5.7.502", "5.7.503", "5.7.705", "5.7.708", "5.7.750"];

    /// Unknown mailbox or domain, or a closed mailbox. Anything else (full
    /// mailbox, spam filter, policy) says nothing about the address.
    private static readonly HashSet<string> AddressCodes = ["5.1.0", "5.1.1", "5.1.2", "5.1.3", "5.1.6", "5.1.10", "5.2.1", "5.4.1"];

    public string Kind => SenderCodes.Contains(Status) ? MarketingBounceKinds.Sender
        : AddressCodes.Contains(Status) ? MarketingBounceKinds.Address : MarketingBounceKinds.Refused;
}

/// Reads what arrives in the marketing mailbox. Pure text rules.
public static partial class MarketingInboundRules
{
    /// Only the official fields of a report count. A mail that merely talks
    /// about an error is no report, so nobody is blocked by a sentence.
    public static MarketingDeliveryReport? ReadReport(string rawMail)
    {
        var action = Action().Match(rawMail);
        var recipient = Recipient().Match(rawMail);
        var status = Status().Match(rawMail);
        if (!action.Success || !recipient.Success || !status.Success) return null;
        return new MarketingDeliveryReport(action.Groups[1].Value.ToLowerInvariant(), status.Groups[1].Value,
            recipient.Groups[1].Value.Trim('<', '>').ToLowerInvariant(), MessageIds(rawMail));
    }

    /// Every Message-ID a reply or report refers to.
    public static IReadOnlyList<string> MessageIds(params string?[] texts)
        => texts.SelectMany(t => BracketedId().Matches(t ?? "")).Select(m => m.Groups[1].Value).Distinct().Take(50).ToList();

    /// Mail programs and servers that report a delivery problem.
    public static bool IsFromMailServer(GraphFullMessage msg)
    {
        var local = msg.From.Address.Split('@')[0];
        return msg.From.Address.Length == 0
            || local.Equals("postmaster", StringComparison.OrdinalIgnoreCase)
            || local.Equals("mailer-daemon", StringComparison.OrdinalIgnoreCase)
            || local.StartsWith("MicrosoftExchange", StringComparison.OrdinalIgnoreCase);
    }

    /// The subject starts with one of the words of Marketing.AutoReplyKeywords.
    public static bool LooksAutomatic(string subject, string? keywords)
        => (keywords ?? "").Split([',', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(k => subject.TrimStart().StartsWith(k, StringComparison.OrdinalIgnoreCase));

    private const RegexOptions Options = RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"^Action:[ \t]*([a-z]+)", Options)]
    private static partial Regex Action();
    [GeneratedRegex(@"^(?:Final|Original)-Recipient:[ \t]*rfc822[ \t]*;[ \t]*([^\s;]+)", Options)]
    private static partial Regex Recipient();
    [GeneratedRegex(@"^Status:[ \t]*([245]\.[0-9]{1,3}\.[0-9]{1,3})", Options)]
    private static partial Regex Status();
    [GeneratedRegex(@"<([^<>\s@]{1,400}@[^<>\s@]{1,255})>", Options)]
    private static partial Regex BracketedId();
}
