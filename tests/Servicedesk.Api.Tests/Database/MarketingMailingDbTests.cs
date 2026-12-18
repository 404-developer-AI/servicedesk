using System.Text;
using Dapper;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Graph.Models.ODataErrors;
using Servicedesk.Api.Tests.TestInfrastructure;
using Servicedesk.Domain.Search;
using Servicedesk.Domain.Taxonomy;
using Servicedesk.Infrastructure.Mail.Graph;
using Servicedesk.Infrastructure.Mail.Ingest;
using Servicedesk.Infrastructure.Marketing;
using Servicedesk.Infrastructure.Persistence.Taxonomy;
using Servicedesk.Infrastructure.Realtime;
using Servicedesk.Infrastructure.Search;
using Servicedesk.Infrastructure.Settings;
using Xunit;

namespace Servicedesk.Api.Tests.Database;

/// Mailings on real SQL: who is mailed, never twice, holding and pausing, and
/// what an answer, an automatic reply and an undeliverable mail do.
[Collection(PostgresCollection.Name)]
public sealed class MarketingMailingDbTests : IAsyncLifetime
{
    private const string Mailbox = "news@example.com";

    private readonly PostgresDatabase _db;
    private readonly InMemorySettingsService _settings = new InMemorySettingsService()
        .With(SettingKeys.Marketing.MaxPerDay, 9000).With(SettingKeys.Marketing.FromMailbox, Mailbox);
    private readonly FakeAuditLogger _audit = new();
    private readonly FakeSender _graph = new();

    public MarketingMailingDbTests(PostgresDatabase db) => _db = db;

    /// The outbox and the mailbox state are install-wide, so start empty.
    public async Task InitializeAsync()
    {
        if (_db.DataSource is null) return; // skipped without a test database
        await ExecAsync("UPDATE marketing_mailings SET state = 'Cancelled' WHERE state IN ('Active','Paused')");
        await ExecAsync("UPDATE marketing_messages SET state = 'Cancelled' WHERE state IN ('Queued','Sending')");
        await ExecAsync("UPDATE marketing_mailbox_state SET hold_until_utc = NULL, consecutive_holds = 0, inbox_mailbox = '', inbox_delta_link = NULL");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private MarketingMailingRepository Mailings => new(_db.DataSource);
    private MarketingOutboxRepository Outbox => new(_db.DataSource);
    private MarketingInboxRepository Inbox => new(_db.DataSource);
    private MarketingAudienceRepository Audience => new(_db.DataSource);
    private MarketingOptOutRepository OptOuts => new(_db.DataSource, new EphemeralDataProtectionProvider());

    private static string Unique(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..18];

    private async Task ExecAsync(string sql, object? args = null)
    {
        await using var c = await _db.DataSource.OpenConnectionAsync();
        await c.ExecuteAsync(sql, args);
    }

    private async Task<T> ScalarAsync<T>(string sql, object? args = null)
    {
        await using var c = await _db.DataSource.OpenConnectionAsync();
        return (await c.ExecuteScalarAsync<T>(sql, args))!;
    }

    private sealed record Setup(Guid User, Guid Category, MarketingTagRules Rules, List<string> Emails, Guid Mailing);

    private static readonly MarketingDesign Design =
        MarketingDesigns.Clean(new MarketingDesign("#007a87", "#f4f5f7", [new MarketingBlock("t", "text", Html: "<p>Hello</p>")])).Design!;

    /// A draft for <paramref name="addresses"/> addresses that share one tag.
    private async Task<Setup> DraftAsync(int addresses, string kind = "Marketing")
    {
        var user = await new DbSeed(_db.DataSource).UserAsync();
        await ExecAsync("UPDATE users SET marketing_enabled = TRUE WHERE id = @user", new { user });
        var category = (await Audience.CreateCategoryAsync(Unique("cat"), "", kind, default)).Id;
        var tag = (await Audience.CreateTagAsync(Unique("tag"), default)).Id;
        var subscribers = new MarketingSubscriberRepository(_db.DataSource);
        var emails = new List<string>();
        for (var i = 0; i < addresses; i++)
        {
            emails.Add($"{Unique("a")}@example.com");
            await subscribers.CreateAsync(new MarketingSubscriberInput(emails[i], "Ann", "Example", "", "Consent", "", [tag]), user, default);
        }
        var (_, mailing) = await Mailings.CreateAsync(new MarketingMailingInput(Unique("news"), null, MarketingAudiences.Everyone, null), user, default);
        return new Setup(user, category, new MarketingTagRules([tag], [], []), emails, mailing);
    }

    private Task<(MarketingConfirmResult Result, int Recipients)> ConfirmAsync(Setup s, int confirmed = 0, int threshold = 500, DateTime? at = null)
        => Mailings.ConfirmAsync(s.Mailing, new MarketingContent("News", "", s.Category, Design), "Tagged", s.Rules, new MarketingTracking(false, false), at, confirmed, threshold, s.User, default);

    private async Task<Setup> StartedAsync(int addresses)
    {
        var s = await DraftAsync(addresses);
        Assert.Equal((MarketingConfirmResult.Ok, addresses), await ConfirmAsync(s));
        return s;
    }

    private IMarketingComposer Composer => Fake<IMarketingComposer>.Create((m, args) => m.Name switch
    {
        nameof(IMarketingComposer.GetSenderAsync) => Task.FromResult<(string?, string?, MarketingSender?)>(
            (null, null, new MarketingSender(Mailbox, "Example", "https://desk.example.com"))),
        nameof(IMarketingComposer.ComposeAsync) => Task.FromResult(Encoding.ASCII.GetBytes(((MarketingRecipient)args![2]!).Email)),
        _ => throw new NotSupportedException(m.Name),
    });

    private static readonly IMarketingSignupSender NoSignups = Fake<IMarketingSignupSender>.Create((m, _) => m.Name switch
    {
        nameof(IMarketingSignupSender.SendNextAsync) => Task.FromResult<TimeSpan?>(null),
        nameof(IMarketingSignupSender.HousekeepAsync) => Task.CompletedTask,
        _ => throw new NotSupportedException(m.Name),
    });

    private MarketingSendService Sender => new(Outbox, Mailings, new MarketingTestRepository(_db.DataSource), NoSignups, Composer, _graph, _settings, _audit, NullLogger<MarketingSendService>.Instance);

    private async Task<MarketingMailing> StateAsync(Setup s) => (await Mailings.GetAsync(s.Mailing, default))!;

    // ---- confirming ---------------------------------------------------------------

    [PostgresFact]
    public async Task Only_reachable_addresses_become_recipients_and_a_draft_starts_once()
    {
        var s = await DraftAsync(4);
        await OptOuts.AddOptOutAsync(s.Emails[0], s.Category, "Recipient", null, default);
        await OptOuts.BlockBouncedAsync(s.Emails[1], "", default);

        Assert.Equal(new MarketingAudienceCount(4, 1, 1, 2), await Mailings.CountAudienceAsync(s.Rules, s.Category, default));
        Assert.Equal((MarketingConfirmResult.Ok, 2), await ConfirmAsync(s));
        Assert.Equal(MarketingConfirmResult.NotDraft, (await ConfirmAsync(s)).Result);

        var (items, total) = await Mailings.ListRecipientsAsync(s.Mailing, "all", null, 1, 50, default);
        Assert.Equal(2, total);
        Assert.Equal(s.Emails.Skip(2).Order(StringComparer.Ordinal), items.Select(i => i.Email).Order(StringComparer.Ordinal));
        Assert.Equal(MarketingWriteResult.InUse, await Mailings.DeleteDraftAsync(s.Mailing, default));
    }

    [PostgresFact]
    public async Task Above_the_threshold_the_exact_number_must_be_confirmed()
    {
        var s = await DraftAsync(3);
        Assert.Equal((MarketingConfirmResult.CountChanged, 3), await ConfirmAsync(s, confirmed: 0, threshold: 2));
        Assert.Equal((MarketingConfirmResult.CountChanged, 3), await ConfirmAsync(s, confirmed: 2, threshold: 2));
        Assert.Equal(("Draft", 0), ((await StateAsync(s)).State, (await StateAsync(s)).Total));
        Assert.Equal((MarketingConfirmResult.Ok, 3), await ConfirmAsync(s, confirmed: 3, threshold: 2));
    }

    // ---- sending ---------------------------------------------------------------------

    [PostgresFact]
    public async Task Everyone_gets_one_mail_and_the_rules_are_checked_again_at_the_last_moment()
    {
        var s = await StartedAsync(3);
        await OptOuts.AddOptOutAsync(s.Emails[0], null, "Recipient", null, default);
        for (var i = 0; i < 6; i++) await Sender.SendNextAsync(default);
        await Sender.HousekeepAsync(default);

        Assert.Equal(s.Emails.Skip(1).Order(StringComparer.Ordinal), _graph.Delivered.Order(StringComparer.Ordinal));
        var m = await StateAsync(s);
        Assert.Equal(("Completed", 2, 1), (m.State, m.Sent, m.Skipped));
        Assert.Contains(_audit.Events, e => e.EventType == "marketing.mailing.completed" && e.Target == s.Mailing.ToString());
    }

    [PostgresFact]
    public async Task A_scheduled_mailing_waits_and_the_daily_limit_holds_the_rest()
    {
        var later = await DraftAsync(1);
        await ConfirmAsync(later, at: DateTime.UtcNow.AddHours(1));
        Assert.Null(await Sender.SendNextAsync(default));

        await StartedAsync(2);
        await ExecAsync("UPDATE marketing_messages SET sent_utc = sent_utc - interval '2 days' WHERE sent_utc IS NOT NULL");
        _settings.With(SettingKeys.Marketing.MaxPerDay, 1);
        Assert.NotNull(await Sender.SendNextAsync(default));
        Assert.Null(await Sender.SendNextAsync(default));
        Assert.Single(_graph.Delivered);
        Assert.InRange((await Sender.GetGateAsync(default)).DailyLimitUntilUtc!.Value, DateTime.UtcNow.AddHours(23), DateTime.UtcNow.AddHours(25));
    }

    [PostgresFact]
    public async Task Throttling_holds_everything_as_long_as_asked_and_loses_nothing()
    {
        var s = await StartedAsync(2);
        _graph.OnSend = _ => throw new ODataError
        {
            ResponseStatusCode = 429, ResponseHeaders = new Dictionary<string, IEnumerable<string>> { ["Retry-After"] = ["600"] },
        };
        Assert.Null(await Sender.SendNextAsync(default));
        _graph.OnSend = null;
        Assert.Null(await Sender.SendNextAsync(default));
        Assert.InRange((await Sender.GetGateAsync(default)).HoldUntilUtc!.Value, DateTime.UtcNow.AddMinutes(9), DateTime.UtcNow.AddMinutes(11));
        Assert.Equal(("Active", 2), ((await StateAsync(s)).State, (await StateAsync(s)).Queued));

        await ExecAsync("UPDATE marketing_mailbox_state SET hold_until_utc = now() - interval '1 second'");
        await Sender.SendNextAsync(default);
        await Sender.SendNextAsync(default);
        Assert.Equal(2, _graph.Delivered.Distinct().Count());
        Assert.Equal(2, _graph.Delivered.Count);
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_unclear_answer_is_looked_up_and_never_mailed_twice(bool wentOut)
    {
        var s = await StartedAsync(1);
        _graph.OnSend = id =>
        {
            if (wentOut) _graph.Deliver(id);
            throw new TaskCanceledException("timeout");
        };
        await Sender.SendNextAsync(default);
        _graph.OnSend = null;
        await ExecAsync("UPDATE marketing_mailbox_state SET hold_until_utc = NULL");
        Assert.Null(await Sender.SendNextAsync(default)); // still Sending, so not repeated

        await ExecAsync("UPDATE marketing_messages SET claimed_utc = now() - interval '10 minutes' WHERE mailing_id = @Mailing", new { s.Mailing });
        await Sender.HousekeepAsync(default);
        await Sender.SendNextAsync(default);
        Assert.Single(_graph.Delivered);
        Assert.Equal(1, (await StateAsync(s)).Sent);
    }

    [PostgresFact]
    public async Task A_refused_mailbox_pauses_everything_and_failing_mails_pause_their_mailing()
    {
        var s = await StartedAsync(7);
        _graph.OnCreate = () => throw new ODataError { ResponseStatusCode = 403 };
        await Sender.SendNextAsync(default);
        var m = await StateAsync(s);
        Assert.Equal(("Paused", "sender_blocked", 7), (m.State, m.PausedCode, m.Queued));
        Assert.Null(await Sender.SendNextAsync(default));

        Assert.True(await Mailings.ResumeAsync(s.Mailing, s.User, default));
        _graph.OnCreate = () => throw new InvalidOperationException("broken image");
        for (var i = 0; i < 7; i++) await Sender.SendNextAsync(default);
        m = await StateAsync(s);
        Assert.Equal(("Paused", "failures", 5, 2), (m.State, m.PausedCode, m.Failed, m.Queued));

        _graph.OnCreate = null;
        Assert.Equal(5, await Mailings.RetryAsync(s.Mailing, s.User, default));
        Assert.True(await Mailings.ResumeAsync(s.Mailing, s.User, default));
        for (var i = 0; i < 8; i++) await Sender.SendNextAsync(default);
        Assert.Equal(7, _graph.Delivered.Count);
    }

    [PostgresFact]
    public async Task A_sender_who_lost_the_flag_stops_the_mailing_and_cancelling_is_final()
    {
        var s = await StartedAsync(2);
        await ExecAsync("UPDATE users SET marketing_enabled = FALSE WHERE id = @User", new { s.User });
        await Sender.SendNextAsync(default);
        Assert.Equal(("Paused", "sender_not_allowed", 2), ((await StateAsync(s)).State, (await StateAsync(s)).PausedCode, (await StateAsync(s)).Queued));
        Assert.True(await Mailings.CancelAsync(s.Mailing, default));
        Assert.False(await Mailings.ResumeAsync(s.Mailing, s.User, default));
        Assert.Equal(2, (await StateAsync(s)).Cancelled);
        Assert.Empty(_graph.Delivered);
    }

    // ---- what comes back ------------------------------------------------------------------

    private readonly List<(Guid Queue, string GraphId)> _ingested = [];
    private Guid _ticket;

    private MarketingInboxService Reader(params InboundMail[] mails)
    {
        var graph = Fake<IGraphMailClient>.Create((m, args) => m.Name switch
        {
            nameof(IGraphMailClient.ListInboxDeltaAsync) => Task.FromResult(new GraphDeltaPage(
                mails.Select(x => new GraphMailSummary(x.Id, $"<{x.Id}@mail>", x.Subject, x.From, "", DateTimeOffset.UtcNow.AddMinutes(1))).ToList(), "delta")),
            nameof(IGraphMailClient.FetchMessageAsync) => Task.FromResult(mails.Single(x => x.Id == (string)args![1]!).Full()),
            nameof(IGraphMailClient.FetchRawMessageAsync) => Task.FromResult<Stream>(
                new MemoryStream(Encoding.ASCII.GetBytes(mails.Single(x => x.Id == (string)args![1]!).Raw))),
            nameof(IGraphMailClient.MarkAsReadAsync) => Task.CompletedTask,
            _ => throw new NotSupportedException(m.Name),
        });
        var ingest = Fake<IMailIngestService>.Create((_, args) =>
        {
            _ingested.Add(((Guid)args![0]!, (string)args[2]!));
            return Task.FromResult(new MailIngestResult(MailIngestOutcome.Created, null, _ticket, null, null));
        });
        var notifier = Fake<ITicketListNotifier>.Create((_, _) => Task.CompletedTask);
        return new MarketingInboxService(Inbox, Mailings, OptOuts, new MarketingSignupRepository(_db.DataSource), Composer, graph, ingest, new TaxonomyRepository(_db.DataSource), notifier,
            _settings, _audit, NullLogger<MarketingInboxService>.Instance);
    }

    private sealed record InboundMail(string Id, string From, string Subject, string? InReplyTo = null, string? AutoSubmitted = null, string Raw = "")
    {
        public GraphFullMessage Full() => new(Id, $"<{Id}@mail>", InReplyTo, null, Subject, new GraphRecipient(From, ""), [], [], [], null, "Body",
            DateTimeOffset.UtcNow, AutoSubmitted, []);
    }

    private async Task<Setup> SentAsync(int addresses)
    {
        var s = await StartedAsync(addresses);
        for (var i = 0; i < addresses; i++) await Sender.SendNextAsync(default);
        return s;
    }

    private Task<string> MessageIdAsync(Setup s, string email) => ScalarAsync<string>(
        "SELECT '<' || internet_message_id || '>' FROM marketing_messages WHERE mailing_id = @Mailing AND email = @email::citext", new { s.Mailing, email });

    private static InboundMail Bounce(string email, string messageId, string status) => new(Unique("b"), "postmaster@example.com", "Undeliverable", null, "auto-replied",
        $"Final-Recipient: rfc822;{email}\r\nAction: failed\r\nStatus: {status}\r\n\r\nMessage-ID: {messageId}\r\n");

    private async Task QueueAsync()
    {
        var seed = new DbSeed(_db.DataSource);
        var queue = await seed.QueueAsync();
        _ticket = await seed.TicketAsync("Answer", await seed.ContactAsync(), queue, await seed.StatusAsync(), await seed.PriorityAsync());
        _settings.With(SettingKeys.Marketing.ReplyQueueId, queue.ToString());
    }

    [PostgresFact]
    public async Task A_real_answer_becomes_a_ticket_and_an_automatic_one_never_does()
    {
        await QueueAsync();
        var s = await SentAsync(3);
        var answer = new InboundMail(Unique("r"), s.Emails[0], "RE: News", await MessageIdAsync(s, s.Emails[0]));
        var away = new InboundMail(Unique("r"), s.Emails[1], "Away", await MessageIdAsync(s, s.Emails[1]), "auto-replied");
        var unmarked = new InboundMail(Unique("r"), s.Emails[2], "Automatisch antwoord: News", await MessageIdAsync(s, s.Emails[2]));
        var stranger = new InboundMail(Unique("r"), $"{Unique("x")}@example.com", "Offer");
        var reader = Reader(answer, away, unmarked, stranger);
        await reader.PollAsync(default);
        await reader.PollAsync(default); // the same page again changes nothing

        Assert.Equal([answer.Id], _ingested.Select(i => i.GraphId));
        var items = (await Mailings.ListRecipientsAsync(s.Mailing, "all", null, 1, 50, default)).Items.ToDictionary(i => i.Email);
        Assert.Equal(_ticket, items[s.Emails[0]].ReplyTicketId);
        Assert.NotNull(items[s.Emails[1]].AutoRepliedUtc);
        Assert.Null(items[s.Emails[1]].RepliedUtc);
        var review = (await Inbox.ListReviewAsync(default)).Where(r => r.FromAddress == unmarked.From || r.FromAddress == stranger.From).ToList();
        Assert.Equal(2, review.Count);

        // By hand: once, and only one person.
        var item = review.Single(r => r.FromAddress == unmarked.From);
        Assert.Equal(MarketingReviewTicketResult.Ok, (await reader.CreateTicketAsync(item.Id, s.User, default)).Result);
        Assert.Equal(MarketingReviewTicketResult.Gone, (await reader.CreateTicketAsync(item.Id, s.User, default)).Result);
    }

    [PostgresFact]
    public async Task Without_a_queue_an_answer_waits_for_review()
    {
        _settings.With(SettingKeys.Marketing.ReplyQueueId, "");
        var s = await SentAsync(1);
        await Reader(new InboundMail(Unique("r"), s.Emails[0], "RE: News", await MessageIdAsync(s, s.Emails[0]))).PollAsync(default);
        Assert.Empty(_ingested);
        Assert.Contains(await Inbox.ListReviewAsync(default), r => r.FromAddress == s.Emails[0] && r.MailingId == s.Mailing);
        Assert.Equal(1, (await StateAsync(s)).Replied);
    }

    [PostgresFact]
    public async Task An_unknown_address_is_blocked_but_a_fake_or_a_policy_report_blocks_nobody()
    {
        var s = await SentAsync(3);
        await Reader(
            Bounce(s.Emails[0], await MessageIdAsync(s, s.Emails[0]), "5.1.1"),
            Bounce(s.Emails[1], await MessageIdAsync(s, s.Emails[1]), "5.7.1"),
            Bounce(s.Emails[2], "<made-up@attacker.example>", "5.1.1")).PollAsync(default);

        Assert.True(await OptOuts.IsBlockedAsync(s.Emails[0], default));
        Assert.False(await OptOuts.IsBlockedAsync(s.Emails[1], default));
        Assert.False(await OptOuts.IsBlockedAsync(s.Emails[2], default));
        Assert.Equal(2, (await StateAsync(s)).Bounced);
    }

    [PostgresFact]
    public async Task Too_many_undeliverable_mails_pause_the_mailing()
    {
        _settings.With(SettingKeys.Marketing.BounceStopMinimum, 2).With(SettingKeys.Marketing.BounceStopPercent, 50);
        var s = await StartedAsync(4);
        for (var i = 0; i < 3; i++) await Sender.SendNextAsync(default);
        var sent = _graph.Delivered.ToList();

        await Reader(Bounce(sent[0], await MessageIdAsync(s, sent[0]), "5.1.1")).PollAsync(default);
        Assert.Equal("Active", (await StateAsync(s)).State);
        await Reader(Bounce(sent[1], await MessageIdAsync(s, sent[1]), "5.1.1")).PollAsync(default);
        Assert.Equal(("Paused", "bounces"), ((await StateAsync(s)).State, (await StateAsync(s)).PausedCode));

        // Resuming starts a new count, so one more doesn't pause it again.
        await Mailings.ResumeAsync(s.Mailing, s.User, default);
        await Reader(Bounce(sent[2], await MessageIdAsync(s, sent[2]), "5.1.1")).PollAsync(default);
        Assert.Equal("Active", (await StateAsync(s)).State);
    }

    [PostgresFact]
    public async Task A_block_of_our_own_mailbox_pauses_everything_and_those_mails_can_go_again()
    {
        var s = await StartedAsync(2);
        var other = await StartedAsync(1);
        await Sender.SendNextAsync(default);
        var email = _graph.Delivered.Single();
        await Reader(Bounce(email, await MessageIdAsync(s, email), "5.1.8")).PollAsync(default);

        Assert.Equal("sender_blocked", (await StateAsync(s)).PausedCode);
        Assert.Equal("sender_blocked", (await StateAsync(other)).PausedCode);
        Assert.False(await OptOuts.IsBlockedAsync(email, default));
        Assert.Equal(1, await Mailings.RetryAsync(s.Mailing, s.User, default));
        Assert.Equal(2, (await StateAsync(s)).Queued);
    }

    [PostgresFact]
    public async Task Mail_from_before_the_mailbox_was_set_is_left_alone()
    {
        var cursor = await Inbox.GetCursorAsync(Mailbox, default);
        await Inbox.SaveCursorAsync("delta-1", "", default);
        Assert.Equal("delta-1", (await Inbox.GetCursorAsync(Mailbox, default)).DeltaLink);
        var moved = await Inbox.GetCursorAsync("other@example.com", default);
        Assert.Null(moved.DeltaLink);
        Assert.True(moved.SinceUtc >= cursor.SinceUtc);
    }

    [PostgresFact]
    public async Task Search_finds_a_mailing_only_with_the_flag()
    {
        var s = await DraftAsync(0);
        var name = (await StateAsync(s)).Name;
        var source = new MarketingMailingSearchSource(_db.DataSource);
        var query = new SearchRequest(name, null, 20, 0);
        IReadOnlySet<string> flag = new HashSet<string> { SearchFeature.Marketing };
        Assert.Equal(s.Mailing.ToString(), (await source.SearchAsync(query, new SearchPrincipal(Guid.NewGuid(), "Agent", [], flag), default)).Hits[0].EntityId);
        foreach (var denied in new[]
        {
            new SearchPrincipal(Guid.NewGuid(), "Agent", []),
            new SearchPrincipal(Guid.NewGuid(), "Admin", null),
            new SearchPrincipal(Guid.NewGuid(), "Customer", [], flag),
        })
            Assert.Empty((await source.SearchAsync(query, denied, default)).Hits);
    }

    /// The mailbox: drafts that leave when sent. The MIME of the fake composer
    /// is just the address.
    private sealed class FakeSender : IGraphMimeSender
    {
        private readonly Dictionary<string, string> _drafts = [];
        private readonly HashSet<string> _sent = [];
        public List<string> Delivered { get; } = [];
        public Action? OnCreate { get; set; }
        public Action<string>? OnSend { get; set; }

        public Task<GraphMimeDraft> CreateDraftAsync(string fromMailbox, byte[] mime, CancellationToken ct)
        {
            OnCreate?.Invoke();
            var id = Guid.NewGuid().ToString("N");
            _drafts[id] = Encoding.ASCII.GetString(mime);
            return Task.FromResult(new GraphMimeDraft(id, $"<{id}@mail.example.com>"));
        }

        public Task SendDraftAsync(string fromMailbox, string draftId, CancellationToken ct)
        {
            OnSend?.Invoke(draftId);
            Deliver(draftId);
            return Task.CompletedTask;
        }

        public void Deliver(string id)
        {
            Delivered.Add(_drafts[id]);
            _sent.Add(id);
        }

        public Task<GraphDraftState> FindDraftAsync(string fromMailbox, string draftId, CancellationToken ct)
            => Task.FromResult(_sent.Contains(draftId) ? GraphDraftState.Sent : _drafts.ContainsKey(draftId) ? GraphDraftState.Draft : GraphDraftState.Gone);

        public Task DeleteDraftAsync(string fromMailbox, string draftId)
        {
            _drafts.Remove(draftId);
            return Task.CompletedTask;
        }

        public Task<GraphSentMailResult> SendMimeAsync(string fromMailbox, byte[] mime, CancellationToken ct) => throw new NotSupportedException();
    }
}
