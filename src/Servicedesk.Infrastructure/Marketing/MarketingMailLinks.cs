using System.Security.Cryptography;
using System.Text;

namespace Servicedesk.Infrastructure.Marketing;

/// What is measured for a mailing.
public sealed record MarketingTracking(bool Opens, bool Clicks);

/// One thing a recipient can click in a mail. A ticket button has no Url but
/// the id of its block.
public sealed record MarketingLink(string Target, string Label, string? BlockId);

/// The links of one mail. With a token they lead through this server, which
/// knows the recipient by it; without one (preview, test mail) they are the
/// links as written. The token is made new for every mail and only its hash
/// is stored.
public sealed class MarketingMailLinks
{
    public const string ApiPath = "/api/marketing-links/";
    public const string TicketPagePath = "/mail-ticket/";
    /// The ticket page shows an example for this token and stores nothing.
    public const string TestToken = "test";
    private const string TicketTarget = "ticket:";

    private readonly string _baseUrl;
    private readonly string? _token;
    private readonly MarketingTracking _tracking;

    public MarketingMailLinks(string baseUrl, string? token, MarketingTracking tracking)
    {
        _baseUrl = baseUrl;
        _token = token;
        _tracking = tracking;
    }

    public string Url(string url) => _token is not null && _tracking.Clicks && IsWeb(url) ? $"{_baseUrl}{ApiPath}{_token}/{Key(url)}" : url;

    public string Ticket(string blockId) => _token is not null && _tracking.Clicks
        ? $"{_baseUrl}{ApiPath}{_token}/{Key(TicketTarget + blockId)}"
        : _baseUrl + TicketPage(_token ?? TestToken, blockId);

    public string? OpenPixel => _token is not null && _tracking.Opens ? $"{_baseUrl}{ApiPath}{_token}/open.gif" : null;

    public static string TicketPage(string token, string blockId) => $"{TicketPagePath}{token}/{blockId}";

    /// True when a mail needs a token of its own.
    public static bool NeedsToken(MarketingDesign design, MarketingTracking tracking)
        => tracking.Opens || tracking.Clicks || design.Blocks.Any(b => b.Type == MarketingBlockTypes.Ticket);

    /// Everything clickable in a design, each target once. A click is only
    /// ever forwarded to a target from this list.
    public static IReadOnlyList<MarketingLink> Of(MarketingDesign design)
    {
        var links = new List<MarketingLink>();
        foreach (var b in design.Blocks)
        {
            if (b.Type == MarketingBlockTypes.Ticket) links.Add(new(TicketTarget + b.Id, b.Text ?? "", b.Id));
            if (b.Url is { Length: > 0 } url && IsWeb(url)) links.Add(new(url, (b.Type == MarketingBlockTypes.Button ? b.Text : b.Alt) ?? "", null));
            links.AddRange(MarketingHtml.Links(b.Html).Where(l => IsWeb(l.Url)).Select(l => new MarketingLink(l.Url, l.Text, null)));
        }
        return links.DistinctBy(l => l.Target).ToList();
    }

    public static MarketingLink? Find(MarketingDesign design, string key) => Of(design).FirstOrDefault(l => Key(l.Target) == key);

    /// Follows from the target itself, so links in mails that are already out
    /// keep working whatever the order of the blocks.
    private static string Key(string target) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(target)))[..16];

    private static bool IsWeb(string url)
        => url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
}
