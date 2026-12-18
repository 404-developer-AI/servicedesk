using Azure.Identity;
using Microsoft.Graph.Models.ODataErrors;

namespace Servicedesk.Infrastructure.Marketing;

/// How fast mails may follow each other.
public static class MarketingPacer
{
    /// Microsoft's limit for one app and mailbox: 150 MB of uploads per 5
    /// minutes. One tenth stays free for everything else on the mailbox.
    private const double UploadBytesPerSecond = 150_000_000 * 0.9 / 300;

    /// The wait after a mail. A mail with large images waits longer, so the
    /// upload limit is never reached; the mail travels base64-encoded.
    public static TimeSpan DelayAfter(long mimeBytes, int mailsPerMinute)
        => TimeSpan.FromSeconds(Math.Max(60.0 / Math.Clamp(mailsPerMinute, 1, 28), mimeBytes * 4 / 3 / UploadBytesPerSecond));
}

public enum MarketingSendErrorKind
{
    /// Microsoft 365 asks to slow down: everything waits, nothing is lost.
    Throttled,
    /// Outage or network trouble: wait and try again.
    Temporary,
    /// The mailbox may not send (blocked, no rights, gone): stop.
    SenderRefused,
    /// Only this mail is refused.
    MailRefused,
}

public sealed record MarketingSendError(MarketingSendErrorKind Kind, TimeSpan? RetryAfter = null);

public static class MarketingSendErrors
{
    private static readonly TimeSpan MaxWait = TimeSpan.FromHours(6);

    private static readonly HashSet<string> SenderCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "ErrorExceededMessageLimit", "ErrorMessageSubmissionBlocked", "ErrorSendAsDenied", "ErrorAccessDenied", "ErrorQuotaExceeded",
        "ErrorAccountDisabled", "ErrorInvalidUser", "ErrorNonExistentMailbox", "MailboxNotEnabledForRESTAPI", "MailboxNotSupportedForRESTAPI",
        "ResourceNotFound", "Request_ResourceNotFound",
    };

    public static MarketingSendError Classify(Exception ex) => ex switch
    {
        ODataError odata => Classify(odata),
        HttpRequestException or TimeoutException or TaskCanceledException or AuthenticationFailedException
            => new(MarketingSendErrorKind.Temporary),
        _ => new(MarketingSendErrorKind.MailRefused),
    };

    private static MarketingSendError Classify(ODataError ex)
    {
        var wait = RetryAfter(ex);
        if (ex.ResponseStatusCode == 429 || (ex.ResponseStatusCode == 503 && wait is not null))
            return new(MarketingSendErrorKind.Throttled, wait);
        // A named refusal of the mailbox counts, whatever the status.
        if (ex.ResponseStatusCode is 401 or 403 || SenderCodes.Contains(ex.Error?.Code ?? "")) return new(MarketingSendErrorKind.SenderRefused);
        return new(ex.ResponseStatusCode >= 500 ? MarketingSendErrorKind.Temporary : MarketingSendErrorKind.MailRefused);
    }

    /// After a send call, only these answers prove that the mail did not go
    /// out. Anything else (a timeout, a 5xx, a 404 after a retry inside the
    /// client) is looked up later and never simply repeated.
    public static bool ProvesNotSent(Exception ex) => ex is ODataError { ResponseStatusCode: 400 or 401 or 403 or 413 or 429 };

    private static TimeSpan? RetryAfter(ODataError ex)
    {
        var value = ex.ResponseHeaders?
            .FirstOrDefault(h => string.Equals(h.Key, "Retry-After", StringComparison.OrdinalIgnoreCase)).Value?.FirstOrDefault();
        TimeSpan? wait = int.TryParse(value, out var seconds) ? TimeSpan.FromSeconds(seconds)
            : DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var at) ? at - DateTimeOffset.UtcNow : null;
        return wait is not { } w || w <= TimeSpan.Zero ? null : w > MaxWait ? MaxWait : w;
    }
}
