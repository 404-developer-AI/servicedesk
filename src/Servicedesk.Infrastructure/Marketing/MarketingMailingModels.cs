namespace Servicedesk.Infrastructure.Marketing;

public static class MarketingMailingStates
{
    public const string Draft = "Draft";
    /// Confirmed: waiting for its moment or going out.
    public const string Active = "Active";
    public const string Paused = "Paused";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
}

public static class MarketingAudiences
{
    public const string Everyone = "Everyone";
    public const string Segment = "Segment";
    /// Who did not react to an earlier mailing.
    public const string Resend = "Resend";
}

/// Why a mailing stands still. User = someone pressed Pause.
public static class MarketingPauseCodes
{
    public const string User = "user";
    public const string Bounces = "bounces";
    public const string SenderBlocked = "sender_blocked";
    public const string Failures = "failures";
    public const string Unreachable = "unreachable";
    public const string Setup = "setup";
    public const string SenderNotAllowed = "sender_not_allowed";
}

public static class MarketingSkipReasons
{
    public const string Blocked = "blocked";
    public const string OptedOut = "opted_out";
    public const string Removed = "removed";
}

public static class MarketingBounceKinds
{
    /// The address does not exist (any more): blocked from now on.
    public const string Address = "Address";
    /// The receiving side refused this mail; says nothing about the address.
    public const string Refused = "Refused";
    /// Microsoft 365 refused us as a sender: every mailing pauses.
    public const string Sender = "Sender";
}

public static class MarketingInboundKinds
{
    public const string Reply = "Reply";
    public const string AutoReply = "AutoReply";
    public const string Bounce = "Bounce";
    public const string Review = "Review";
    public const string Ignored = "Ignored";
}

/// Track null = the default for the kind of mail.
public sealed record MarketingMailingInput(string Name, Guid? TemplateId, string Audience, Guid? SegmentId, bool? TrackOpens = null, bool? TrackClicks = null,
    MarketingTestInput? Test = null);

public sealed class MarketingMailing
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public Guid? TemplateId { get; set; }
    public string Audience { get; set; } = string.Empty;
    public Guid? SegmentId { get; set; }
    public string AudienceLabel { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public Guid? CategoryId { get; set; }
    public DateTime? ScheduledUtc { get; set; }
    public DateTime? ConfirmedUtc { get; set; }
    public DateTime? CompletedUtc { get; set; }
    public string? PausedCode { get; set; }
    public string PausedReason { get; set; } = string.Empty;
    public string? SentBy { get; set; }
    public DateTime UpdatedUtc { get; set; }
    public int Total { get; set; }
    public int Queued { get; set; }
    public int Sent { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    public int Cancelled { get; set; }
    public int Bounced { get; set; }
    public int Replied { get; set; }
    public int AutoReplied { get; set; }
    /// Null while a draft follows the defaults.
    public bool? TrackOpens { get; set; }
    public bool? TrackClicks { get; set; }
    public Guid? ResendOfId { get; set; }
    /// The mailing that was sent after this one to who did not react.
    public Guid? ResentById { get; set; }
    /// A click counts as an open: it can't be done without one.
    public int Opened { get; set; }
    public int Clicked { get; set; }
    public int Requested { get; set; }
    /// Unsubscribed themselves after this mail and before the next one.
    public int Unsubscribed { get; set; }
    /// Null = no A/B test; the other test fields then mean nothing.
    public string? TestKind { get; set; }
    public string TestSubject { get; set; } = string.Empty;
    public Guid? TestTemplateId { get; set; }
    public int TestPercent { get; set; }
    public int TestHours { get; set; }
    public string TestBy { get; set; } = MarketingTestWinners.Clicks;
    public string? TestWinner { get; set; }
    public DateTime? TestDecidedUtc { get; set; }
}

/// Who a mailing would reach now.
public sealed record MarketingAudienceCount(int Total, int Blocked, int OptedOut, int Reachable);

public enum MarketingConfirmResult { Ok, NotDraft, Empty, CountChanged }

public sealed class MarketingMailingRecipient
{
    public Guid Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string? SkipReason { get; set; }
    public string LastError { get; set; } = string.Empty;
    public DateTime? SentUtc { get; set; }
    public string? BounceKind { get; set; }
    public string? BounceStatus { get; set; }
    public DateTime? RepliedUtc { get; set; }
    public DateTime? AutoRepliedUtc { get; set; }
    public Guid? ReplyTicketId { get; set; }
    public long? ReplyTicketNumber { get; set; }
    public DateTime? OpenedUtc { get; set; }
    public DateTime? ClickedUtc { get; set; }
    /// A or B in a mailing with a test; null = waits for the winner.
    public string? Variant { get; set; }
    public Guid? RequestTicketId { get; set; }
    public long? RequestTicketNumber { get; set; }
}

/// A claimed outbox row with everything the send step needs.
public sealed class ClaimedMarketingMessage
{
    public Guid Id { get; set; }
    public Guid MailingId { get; set; }
    public string MailingName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public int Attempts { get; set; }
    public string Subject { get; set; } = string.Empty;
    public string Preheader { get; set; } = string.Empty;
    public Guid CategoryId { get; set; }
    public string Design { get; set; } = string.Empty;
    public bool TrackOpens { get; set; }
    public bool TrackClicks { get; set; }
    /// The person who confirmed the mailing may still do so.
    public bool SenderAllowed { get; set; }
    /// As the address is now; Reachable false = skip.
    public bool OnList { get; set; }
    public bool Blocked { get; set; }
    public bool Reachable { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string CompanyName { get; set; } = string.Empty;
}

/// Why nothing may go out now, if so.
public sealed record MarketingSendGate(DateTime? HoldUntilUtc, string HoldReason, int ConsecutiveHolds, DateTime? DailyLimitUntilUtc);

public sealed class MarketingReviewItem
{
    public Guid Id { get; set; }
    public string FromAddress { get; set; } = string.Empty;
    public string FromName { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string Snippet { get; set; } = string.Empty;
    public DateTime ReceivedUtc { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string? MailingName { get; set; }
    public Guid? MailingId { get; set; }
}
