using System.Net;

namespace Servicedesk.Infrastructure.Marketing;

/// Every text of a sign-up form: its page, the confirmation mail and the page
/// behind that mail. All of them can be written in the language of the readers.
public sealed record MarketingFormTexts(
    string Title, string Intro, string EmailLabel, string FirstNameLabel, string LastNameLabel, string CompanyLabel, string Consent, string Button,
    string Done, string MailSubject, string MailText, string MailButton, string MailReason, string ConfirmTitle, string ConfirmButton, string Confirmed)
{
    /// One line unless Lines; required unless said otherwise.
    private sealed record Rule(string Label, Func<MarketingFormTexts, string> Get, int Max, bool Required = true, bool Lines = false);

    private static readonly Rule[] Rules =
    [
        new("Title", t => t.Title, 120), new("Introduction", t => t.Intro, 1000, Required: false, Lines: true),
        new("E-mail label", t => t.EmailLabel, 60), new("First name label", t => t.FirstNameLabel, 60), new("Last name label", t => t.LastNameLabel, 60),
        new("Company label", t => t.CompanyLabel, 60), new("Line above the button", t => t.Consent, 500, Required: false, Lines: true),
        new("Button", t => t.Button, 60), new("After signing up", t => t.Done, 500, Lines: true),
        new("Mail subject", t => t.MailSubject, 150), new("Mail text", t => t.MailText, 1000, Lines: true), new("Mail button", t => t.MailButton, 60),
        new("Line under the mail", t => t.MailReason, 300), new("Confirmation title", t => t.ConfirmTitle, 120),
        new("Confirmation button", t => t.ConfirmButton, 60), new("After confirming", t => t.Confirmed, 500, Lines: true),
    ];

    /// Trimmed texts, or what is wrong with them.
    public static (string? Error, MarketingFormTexts? Texts) Clean(MarketingFormTexts? input)
    {
        if (input is null) return ("The form has no texts.", null);
        static string T(string? s) => (s ?? "").Trim().ReplaceLineEndings("\n");
        var t = new MarketingFormTexts(T(input.Title), T(input.Intro), T(input.EmailLabel), T(input.FirstNameLabel), T(input.LastNameLabel),
            T(input.CompanyLabel), T(input.Consent), T(input.Button), T(input.Done), T(input.MailSubject), T(input.MailText), T(input.MailButton),
            T(input.MailReason), T(input.ConfirmTitle), T(input.ConfirmButton), T(input.Confirmed));
        foreach (var rule in Rules)
        {
            var value = rule.Get(t);
            if (rule.Required && value.Length == 0) return ($"{rule.Label} is required.", null);
            if (value.Length > rule.Max) return ($"{rule.Label}: at most {rule.Max} characters.", null);
            if (value.Any(c => char.IsControl(c) && !(rule.Lines && c == '\n'))) return ($"{rule.Label} must be a single line.", null);
        }
        return (null, t);
    }

    /// The confirmation mail. Nothing the visitor typed is in it: anyone can
    /// enter somebody else's address, so it must never carry their text.
    public MarketingContent Mail(string confirmUrl) => new(MailSubject, "", null, new MarketingDesign("#007a87", "#f4f5f7",
    [
        new("text", MarketingBlockTypes.Text, Html: string.Concat(MailText.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => $"<p>{WebUtility.HtmlEncode(line)}</p>"))),
        new("button", MarketingBlockTypes.Button, Text: MailButton, Url: confirmUrl, Align: "left"),
    ]));
}

/// Whoever confirms gets the tags, and is subscribed to the category.
public sealed record MarketingFormInput(string Name, Guid CategoryId, IReadOnlyList<Guid> TagIds, bool AskName, bool AskCompany, bool IsActive, MarketingFormTexts Texts);

public sealed record MarketingForm(Guid Id, string Name, Guid CategoryId, Guid[] TagIds, bool AskName, bool AskCompany, bool IsActive,
    MarketingFormTexts Texts, int Waiting, int Confirmed, DateTime UpdatedUtc);

/// What a visitor entered. Fields the form does not ask are not stored.
public sealed record MarketingSignupInput(string Email, string FirstName, string LastName, string CompanyName);

public enum MarketingSignupResult
{
    /// Also when nothing is sent (blocked, asked just before): the page never
    /// tells whether an address is known.
    Accepted,
    /// The limit per hour of this installation.
    Busy,
    NotFound,
}

/// What the link in the confirmation mail leads to.
public sealed record MarketingSignupView(string Email, bool IsConfirmed, MarketingFormTexts Texts);

public sealed record ClaimedMarketingSignup(Guid Id, string Email, int Attempts, MarketingFormTexts Texts);
