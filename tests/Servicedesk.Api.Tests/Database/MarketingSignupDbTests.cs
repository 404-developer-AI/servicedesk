using System.Text;
using Dapper;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Graph.Models.ODataErrors;
using Servicedesk.Api.Tests.TestInfrastructure;
using Servicedesk.Domain.Search;
using Servicedesk.Infrastructure.Mail.Graph;
using Servicedesk.Infrastructure.Marketing;
using Servicedesk.Infrastructure.Search;
using Servicedesk.Infrastructure.Settings;
using Xunit;

namespace Servicedesk.Api.Tests.Database;

/// Sign-up forms on real SQL: nobody joins the list without the link in the
/// mail, what confirming changes, the limits, and the confirmation mails.
[Collection(PostgresCollection.Name)]
public sealed class MarketingSignupDbTests : IAsyncLifetime
{
    private const int Days = 14;

    private readonly PostgresDatabase _db;
    private readonly FakeAuditLogger _audit = new();
    private readonly InMemorySettingsService _settings = new();

    public MarketingSignupDbTests(PostgresDatabase db) => _db = db;

    public async Task InitializeAsync()
    {
        if (_db.DataSource is null) return; // skipped without a test database
        await ExecAsync("DELETE FROM marketing_signups");
        await ExecAsync("UPDATE marketing_mailbox_state SET hold_until_utc = NULL, consecutive_holds = 0");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private MarketingFormRepository Forms => new(_db.DataSource);
    private MarketingSignupRepository Signups => new(_db.DataSource);
    private MarketingAudienceRepository Audience => new(_db.DataSource);
    private MarketingSubscriberRepository Subscribers => new(_db.DataSource);
    private MarketingOptOutRepository OptOuts => new(_db.DataSource, new EphemeralDataProtectionProvider());

    private static string Unique(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..18];
    private static string Address() => $"{Unique("s")}@example.com";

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

    internal static readonly MarketingFormTexts Texts = new("Our newsletter", "News once a month.", "E-mail", "First name", "Last name", "Company",
        "You can unsubscribe at any time.", "Sign up", "Check your mail.", "Confirm your subscription", "Press the button.\nThen you are subscribed.",
        "Yes, subscribe me", "Someone entered this address on our form.", "Confirm", "Confirm", "You are subscribed.");

    private sealed record Setup(Guid Form, Guid User, Guid Category, Guid Tag, MarketingFormInput Input);

    private async Task<Setup> FormAsync(bool askName = true)
    {
        var user = await new DbSeed(_db.DataSource).UserAsync();
        var category = (await Audience.CreateCategoryAsync(Unique("cat"), "", "Marketing", default)).Id;
        var tag = (await Audience.CreateTagAsync(Unique("tag"), default)).Id;
        var input = new MarketingFormInput(Unique("form"), category, [tag], askName, false, true, Texts);
        var (result, id) = await Forms.SaveAsync(null, input, user, default);
        Assert.Equal(MarketingWriteResult.Ok, result);
        return new Setup(id, user, category, tag, input);
    }

    private Task<MarketingSignupResult> SignUpAsync(Setup s, string email, int maxPerHour = 1000)
        => Signups.AddAsync(s.Form, new MarketingSignupInput(email, "Ann", "Example", "Example BV"), maxPerHour, default);

    /// The mailbox: remembers the link of each mail by address.
    private sealed class Mailbox : IGraphMimeSender
    {
        public Dictionary<string, string> Tokens { get; } = [];
        public List<string> MessageIds { get; } = [];
        public int Sent { get; private set; }
        public Exception? Fail { get; set; }
        public GraphDraftState Found { get; set; } = GraphDraftState.Gone;

        public Task<GraphMimeDraft> CreateDraftAsync(string fromMailbox, byte[] mime, CancellationToken ct)
        {
            var parts = Encoding.ASCII.GetString(mime).Split(' ');
            Tokens[parts[0]] = parts[1][(parts[1].LastIndexOf('/') + 1)..];
            MessageIds.Add($"{Guid.NewGuid():N}@mail.example.com");
            return Task.FromResult(new GraphMimeDraft("draft", $"<{MessageIds[^1]}>"));
        }

        public Task SendDraftAsync(string fromMailbox, string draftId, CancellationToken ct)
        {
            if (Fail is not null) throw Fail;
            Sent++;
            return Task.CompletedTask;
        }

        public Task<GraphDraftState> FindDraftAsync(string fromMailbox, string draftId, CancellationToken ct) => Task.FromResult(Found);
        public Task DeleteDraftAsync(string fromMailbox, string draftId) => Task.CompletedTask;
        public Task<GraphSentMailResult> SendMimeAsync(string fromMailbox, byte[] mime, CancellationToken ct) => throw new NotSupportedException();
    }

    private MarketingSignupSender Sender(Mailbox mailbox) => new(Signups, new MarketingOutboxRepository(_db.DataSource), new MarketingMailingRepository(_db.DataSource),
        Fake<IMarketingComposer>.Create((m, args) => m.Name switch
        {
            nameof(IMarketingComposer.GetSenderAsync) => Task.FromResult<(string?, string?, MarketingSender?)>(
                (null, null, new MarketingSender("news@example.com", "Example", "https://desk.example.com"))),
            nameof(IMarketingComposer.ComposeSignupAsync) => Task.FromResult(Encoding.ASCII.GetBytes($"{args![2]} {args[3]}")),
            _ => throw new NotSupportedException(m.Name),
        }), mailbox, _settings, _audit, NullLogger<MarketingSignupSender>.Instance);

    /// Signs up and returns the token of the confirmation mail.
    private async Task<string> MailedAsync(Setup s, string email)
    {
        Assert.Equal(MarketingSignupResult.Accepted, await SignUpAsync(s, email));
        var mailbox = new Mailbox();
        Assert.NotNull(await Sender(mailbox).SendNextAsync(default));
        return mailbox.Tokens[email];
    }

    private async Task<MarketingSubscriber?> SubscriberAsync(string email)
    {
        var id = await ScalarAsync<Guid?>("SELECT id FROM marketing_subscribers WHERE email = @email::citext", new { email });
        return id is { } found ? await Subscribers.GetAsync(found, default) : null;
    }

    private Task<string> StateAsync(string email) => ScalarAsync<string>("SELECT state FROM marketing_signups WHERE email = @email::citext", new { email });

    [PostgresFact]
    public async Task Only_the_link_in_the_mail_puts_an_address_on_the_list()
    {
        var s = await FormAsync();
        var email = Address();
        var token = await MailedAsync(s, email);
        Assert.Null(await SubscriberAsync(email));
        // Opening the link changes nothing either.
        Assert.False((await Signups.FindAsync(token, Days, default))!.IsConfirmed);
        Assert.Null(await SubscriberAsync(email));

        Assert.Equal(email, await Signups.ConfirmAsync(token, Days, default));
        var person = (await SubscriberAsync(email))!;
        Assert.Equal(("Ann", "Example", "", "Consent", "Form"), (person.FirstName, person.LastName, person.CompanyName, person.ConsentBasis, person.Source));
        Assert.Contains(s.Input.Name, person.ConsentNote);
        Assert.Equal([s.Tag], person.TagIds);
        Assert.Contains("You can unsubscribe at any time.", await ScalarAsync<string>("SELECT consent_text FROM marketing_signups WHERE email = @email::citext", new { email }));

        // The old link never undoes a later unsubscribe.
        await OptOuts.AddOptOutAsync(email, s.Category, "Recipient", null, default);
        Assert.Equal("", await Signups.ConfirmAsync(token, Days, default));
        Assert.Equal([s.Category], (await SubscriberAsync(email))!.OptedOutCategoryIds);
        Assert.Null(await Signups.ConfirmAsync("nonsense", Days, default));
    }

    [PostgresFact]
    public async Task Confirming_lifts_only_what_they_sign_up_for()
    {
        var s = await FormAsync();
        var other = (await Audience.CreateCategoryAsync(Unique("cat"), "", "Marketing", default)).Id;
        var service = (await Audience.CreateCategoryAsync(Unique("cat"), "", "Service", default)).Id;
        var email = Address();
        await Subscribers.CreateAsync(new MarketingSubscriberInput(email, "Anna", "", "", "Customer", "Known", []), s.User, default);
        await OptOuts.AddOptOutAsync(email, null, "Recipient", null, default);
        await OptOuts.AddOptOutAsync(email, s.Category, "Agent", null, default);

        Assert.Equal(email, await Signups.ConfirmAsync(await MailedAsync(s, email), Days, default));
        var person = (await SubscriberAsync(email))!;
        Assert.Equal(("Anna", "", "Consent"), (person.FirstName, person.LastName, person.ConsentBasis));
        Assert.False(person.OptedOutOfAll);
        Assert.Contains(other, person.OptedOutCategoryIds);
        Assert.DoesNotContain(s.Category, person.OptedOutCategoryIds);
        Assert.DoesNotContain(service, person.OptedOutCategoryIds);
    }

    [PostgresFact]
    public async Task Limits_stop_a_robot_without_telling_anything_about_an_address()
    {
        var s = await FormAsync();
        var blocked = Address();
        await OptOuts.BlockBouncedAsync(blocked, "", default);
        Assert.Equal(MarketingSignupResult.Accepted, await SignUpAsync(s, blocked));
        var email = Address();
        Assert.Equal(MarketingSignupResult.Accepted, await SignUpAsync(s, email));
        Assert.Equal(MarketingSignupResult.Accepted, await SignUpAsync(s, email.ToUpperInvariant()));
        Assert.Equal(1, await ScalarAsync<int>("SELECT count(*)::int FROM marketing_signups"));
        // The limit of the hour answers everyone the same.
        Assert.Equal(MarketingSignupResult.Busy, await SignUpAsync(s, Address(), maxPerHour: 1));
        Assert.Equal(MarketingSignupResult.Busy, await SignUpAsync(s, blocked, maxPerHour: 1));

        // At most three mails a day to one address.
        for (var i = 0; i < 5; i++)
        {
            await ExecAsync("UPDATE marketing_signups SET created_utc = created_utc - interval '11 minutes'");
            await SignUpAsync(s, email);
        }
        Assert.Equal(3, await ScalarAsync<int>("SELECT count(*)::int FROM marketing_signups"));

        await Forms.SaveAsync(s.Form, s.Input with { IsActive = false }, s.User, default);
        Assert.Equal(MarketingSignupResult.NotFound, await SignUpAsync(s, Address()));
    }

    [PostgresFact]
    public async Task A_link_expires_and_what_was_not_confirmed_is_deleted()
    {
        var s = await FormAsync();
        var late = Address();
        var token = await MailedAsync(s, late);
        var kept = Address();
        await Signups.ConfirmAsync(await MailedAsync(s, kept), Days, default);
        await ExecAsync("UPDATE marketing_signups SET created_utc = now() - interval '15 days'");
        Assert.Null(await Signups.FindAsync(token, Days, default));
        Assert.Null(await Signups.ConfirmAsync(token, Days, default));
        Assert.Equal(1, await Signups.PurgeAsync(Days, default));
        Assert.Equal("Confirmed", await StateAsync(kept));

        // The proof goes when the address goes.
        await Subscribers.DeleteAsync((await SubscriberAsync(kept))!.Id, default);
        Assert.Equal(1, await Signups.PurgeAsync(Days, default));
    }

    [PostgresFact]
    public async Task An_unclear_send_is_looked_up_and_not_repeated()
    {
        var s = await FormAsync();
        var email = Address();
        await SignUpAsync(s, email);
        var mailbox = new Mailbox { Fail = new HttpRequestException("timeout") };
        Assert.Equal(TimeSpan.Zero, await Sender(mailbox).SendNextAsync(default));
        Assert.Equal("Sending", await StateAsync(email));
        Assert.NotNull((await new MarketingOutboxRepository(_db.DataSource).GetGateAsync(9000, default)).HoldUntilUtc);
        mailbox.Fail = null;
        Assert.Null(await Sender(mailbox).SendNextAsync(default));

        await ExecAsync("UPDATE marketing_signups SET claimed_utc = now() - interval '10 minutes'");
        mailbox.Found = GraphDraftState.Sent;
        await Sender(mailbox).HousekeepAsync("news@example.com", default);
        Assert.Equal("Sent", await StateAsync(email));
        Assert.Equal(0, mailbox.Sent);

        // A refusal that proves nothing was sent puts it back.
        var second = Address();
        await SignUpAsync(s, second);
        mailbox.Fail = new ODataError { ResponseStatusCode = 429 };
        await Sender(mailbox).SendNextAsync(default);
        Assert.Equal("Queued", await StateAsync(second));
    }

    [PostgresFact]
    public async Task An_undeliverable_confirmation_mail_closes_the_sign_up()
    {
        var s = await FormAsync();
        var email = Address();
        await SignUpAsync(s, email);
        var mailbox = new Mailbox();
        await Sender(mailbox).SendNextAsync(default);
        Assert.False(await Signups.MarkUndeliverableAsync(["other@mail.example.com"], "5.1.1", default));
        Assert.True(await Signups.MarkUndeliverableAsync(mailbox.MessageIds, "5.1.1", default));
        Assert.Equal("Failed", await StateAsync(email));
    }

    [PostgresFact]
    public async Task A_form_keeps_its_tags_and_deleting_it_stops_open_links()
    {
        var s = await FormAsync(askName: false);
        Assert.Equal(MarketingWriteResult.NameTaken, (await Forms.SaveAsync(null, s.Input, s.User, default)).Result);
        Assert.Equal(MarketingWriteResult.NotFound, (await Forms.SaveAsync(s.Form, s.Input with { TagIds = [Guid.NewGuid()] }, s.User, default)).Result);
        Assert.Equal(MarketingWriteResult.InUse, await Audience.DeleteTagAsync(s.Tag, default));
        var done = Address();
        await Signups.ConfirmAsync(await MailedAsync(s, done), Days, default);
        // Not asked, so not stored.
        Assert.Equal("", (await SubscriberAsync(done))!.FirstName);
        var open = await MailedAsync(s, Address());
        var form = (await Forms.GetAsync(s.Form, default))!;
        Assert.Equal((1, 1, Texts), (form.Waiting, form.Confirmed, form.Texts));

        Assert.True(await Forms.DeleteAsync(s.Form, default));
        Assert.Null(await Signups.FindAsync(open, Days, default));
        Assert.Equal("Confirmed", await StateAsync(done));
        Assert.Equal(1, await ScalarAsync<int>("SELECT count(*)::int FROM marketing_signups"));
    }

    [PostgresFact]
    public async Task Search_finds_a_form_only_with_the_flag()
    {
        var s = await FormAsync();
        var source = new MarketingFormSearchSource(_db.DataSource);
        var query = new SearchRequest(s.Input.Name, null, 20, 0);
        IReadOnlySet<string> flag = new HashSet<string> { SearchFeature.Marketing };
        Assert.Equal(s.Form.ToString(), (await source.SearchAsync(query, new SearchPrincipal(Guid.NewGuid(), "Agent", [], flag), default)).Hits[0].EntityId);
        foreach (var denied in new[]
        {
            new SearchPrincipal(Guid.NewGuid(), "Agent", []),
            new SearchPrincipal(Guid.NewGuid(), "Admin", null),
            new SearchPrincipal(Guid.NewGuid(), "Customer", [], flag),
        })
            Assert.Empty((await source.SearchAsync(query, denied, default)).Hits);
    }
}
