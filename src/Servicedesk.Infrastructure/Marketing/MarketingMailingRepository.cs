using System.Text.Json;
using Dapper;
using Npgsql;

namespace Servicedesk.Infrastructure.Marketing;

/// Mailings: drafts, confirming (which fixes content and recipients), state
/// changes and the recipient list. Every state change is one guarded UPDATE.
public interface IMarketingMailingRepository
{
    Task<IReadOnlyList<MarketingMailing>> ListAsync(CancellationToken ct);
    Task<MarketingMailing?> GetAsync(Guid id, CancellationToken ct);
    /// What was confirmed; null for a draft.
    Task<MarketingContent?> GetContentAsync(Guid id, bool versionB, CancellationToken ct);
    /// NotFound also covers a template or segment that no longer exists.
    Task<(MarketingWriteResult Result, Guid Id)> CreateAsync(MarketingMailingInput input, Guid userId, CancellationToken ct);
    /// InUse = no longer a draft.
    Task<MarketingWriteResult> UpdateAsync(Guid id, MarketingMailingInput input, CancellationToken ct);
    Task<MarketingWriteResult> DeleteDraftAsync(Guid id, CancellationToken ct);
    /// A draft of the same template to who did not react. NotFound = this
    /// mailing is not finished or its clicks were not measured; InUse = done before.
    Task<(MarketingWriteResult Result, Guid Id)> CreateResendAsync(Guid sourceId, Guid userId, CancellationToken ct);

    Task<MarketingAudienceCount> CountAudienceAsync(MarketingTagRules rules, Guid categoryId, CancellationToken ct);
    /// Copies content and recipients into the mailing. Above
    /// <paramref name="threshold"/> recipients the number must be exactly the
    /// one the user confirmed.
    Task<(MarketingConfirmResult Result, int Recipients)> ConfirmAsync(Guid id, MarketingContent content, string audienceLabel,
        MarketingTagRules rules, MarketingTracking tracking, DateTime? scheduledUtc, int confirmedRecipients, int threshold, Guid userId,
        CancellationToken ct, MarketingFrozenTest? test = null);

    Task<bool> PauseAsync(Guid id, string code, string reason, CancellationToken ct);
    /// Pauses everything that is going out; returns the paused mailings.
    Task<IReadOnlyList<Guid>> PauseAllAsync(string code, string reason, CancellationToken ct);
    /// The resuming user becomes the sender the rules are checked against.
    Task<bool> ResumeAsync(Guid id, Guid userId, CancellationToken ct);
    Task<bool> CancelAsync(Guid id, CancellationToken ct);
    /// Queues failed mails, and mails refused because of us as a sender, again.
    Task<int> RetryAsync(Guid id, Guid userId, CancellationToken ct);
    /// Mailings whose last mail just settled.
    Task<IReadOnlyList<(Guid Id, string Name)>> CompleteSettledAsync(CancellationToken ct);

    Task<(IReadOnlyList<MarketingMailingRecipient> Items, int Total)> ListRecipientsAsync(
        Guid id, string filter, string? search, int page, int pageSize, CancellationToken ct);
}

public sealed class MarketingMailingRepository : IMarketingMailingRepository
{
    private const string Columns = """
        g.id AS Id, g.name AS Name, g.state AS State, g.template_id AS TemplateId, g.audience AS Audience, g.segment_id AS SegmentId,
        CASE WHEN g.state = 'Draft' THEN COALESCE(s.name::text, 'No reaction to ' || prev.name, '') ELSE g.audience_label END AS AudienceLabel,
        CASE WHEN g.state = 'Draft' THEN COALESCE(t.subject, '') ELSE g.subject END AS Subject,
        CASE WHEN g.state = 'Draft' THEN t.category_id ELSE g.category_id END AS CategoryId,
        g.scheduled_utc AS ScheduledUtc, g.confirmed_utc AS ConfirmedUtc, g.completed_utc AS CompletedUtc,
        g.paused_code AS PausedCode, g.paused_reason AS PausedReason, u.email::text AS SentBy, g.updated_utc AS UpdatedUtc,
        g.track_opens AS TrackOpens, g.track_clicks AS TrackClicks, g.resend_of_id AS ResendOfId,
        (SELECT later.id FROM marketing_mailings later WHERE later.resend_of_id = g.id AND later.state <> 'Cancelled') AS ResentById,
        g.test_kind AS TestKind, g.test_subject AS TestSubject, g.test_template_id AS TestTemplateId, g.test_percent AS TestPercent,
        g.test_hours AS TestHours, g.test_by AS TestBy, g.test_winner AS TestWinner, g.test_decided_utc AS TestDecidedUtc,
        n.*
        """;

    private const string From = """
        FROM marketing_mailings g
        LEFT JOIN marketing_templates t ON t.id = g.template_id
        LEFT JOIN marketing_segments s ON s.id = g.segment_id
        LEFT JOIN users u ON u.id = g.sent_by_user_id
        LEFT JOIN marketing_mailings prev ON prev.id = g.resend_of_id
        CROSS JOIN LATERAL (
            SELECT count(*)::int AS Total,
                   (count(*) FILTER (WHERE m.state IN ('Queued','Sending')))::int AS Queued,
                   (count(*) FILTER (WHERE m.state = 'Sent'))::int AS Sent,
                   (count(*) FILTER (WHERE m.state = 'Skipped'))::int AS Skipped,
                   (count(*) FILTER (WHERE m.state = 'Failed'))::int AS Failed,
                   (count(*) FILTER (WHERE m.state = 'Cancelled'))::int AS Cancelled,
                   (count(*) FILTER (WHERE m.bounced_utc IS NOT NULL))::int AS Bounced,
                   (count(*) FILTER (WHERE m.replied_utc IS NOT NULL))::int AS Replied,
                   (count(*) FILTER (WHERE m.auto_replied_utc IS NOT NULL))::int AS AutoReplied,
                   (count(*) FILTER (WHERE m.opened_utc IS NOT NULL OR m.clicked_utc IS NOT NULL))::int AS Opened,
                   (count(*) FILTER (WHERE m.clicked_utc IS NOT NULL))::int AS Clicked,
                   (count(*) FILTER (WHERE EXISTS (
                        SELECT 1 FROM marketing_ticket_requests r WHERE r.message_id = m.id AND r.ticket_id IS NOT NULL)))::int AS Requested,
                   (count(*) FILTER (WHERE m.state = 'Sent' AND EXISTS (
                        SELECT 1 FROM marketing_opt_outs o
                        WHERE o.email = m.email AND o.source = 'Recipient' AND o.created_utc >= m.sent_utc
                          AND NOT EXISTS (SELECT 1 FROM marketing_messages later
                                          WHERE later.email = m.email AND later.sent_utc > m.sent_utc AND later.sent_utc <= o.created_utc))))::int AS Unsubscribed
            FROM marketing_messages m WHERE m.mailing_id = g.id) n
        """;

    private readonly NpgsqlDataSource _dataSource;

    public MarketingMailingRepository(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public async Task<IReadOnlyList<MarketingMailing>> ListAsync(CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return (await conn.QueryAsync<MarketingMailing>(new CommandDefinition(
            $"SELECT {Columns} {From} ORDER BY COALESCE(g.confirmed_utc, g.updated_utc) DESC, g.id LIMIT 500", cancellationToken: ct))).AsList();
    }

    public async Task<MarketingMailing?> GetAsync(Guid id, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.QuerySingleOrDefaultAsync<MarketingMailing>(new CommandDefinition(
            $"SELECT {Columns} {From} WHERE g.id = @id", new { id }, cancellationToken: ct));
    }

    public async Task<MarketingContent?> GetContentAsync(Guid id, bool versionB, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<(string Subject, string Preheader, Guid? CategoryId, string? Design)>(new CommandDefinition(
            versionB
                ? "SELECT subject_b, preheader_b, category_id, design_b::text FROM marketing_mailings WHERE id = @id"
                : "SELECT subject, preheader, category_id, design::text FROM marketing_mailings WHERE id = @id", new { id }, cancellationToken: ct));
        return row.Design is null ? null : ReadContent(row.Subject, row.Preheader, row.CategoryId, row.Design);
    }

    internal static MarketingContent ReadContent(string subject, string preheader, Guid? categoryId, string design)
        => new(subject, preheader, categoryId, JsonSerializer.Deserialize<MarketingDesign>(design, MarketingTemplateRepository.Json)!);

    public async Task<(MarketingWriteResult Result, Guid Id)> CreateAsync(MarketingMailingInput input, Guid userId, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        try
        {
            return (MarketingWriteResult.Ok, await conn.ExecuteScalarAsync<Guid>(new CommandDefinition("""
                INSERT INTO marketing_mailings (name, template_id, audience, segment_id, track_opens, track_clicks, created_by_user_id)
                VALUES (@Name, @TemplateId, @Audience, @SegmentId, @TrackOpens, @TrackClicks, @userId) RETURNING id
                """, new { input.Name, input.TemplateId, input.Audience, input.SegmentId, input.TrackOpens, input.TrackClicks, userId }, cancellationToken: ct)));
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation) { return (MarketingWriteResult.NotFound, Guid.Empty); }
    }

    public async Task<MarketingWriteResult> UpdateAsync(Guid id, MarketingMailingInput input, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        try
        {
            var rows = await conn.ExecuteAsync(new CommandDefinition("""
                UPDATE marketing_mailings
                SET name = @Name, template_id = @TemplateId, audience = @Audience, segment_id = @SegmentId,
                    track_opens = @TrackOpens, track_clicks = @TrackClicks, updated_utc = now(),
                    test_kind = @testKind, test_subject = COALESCE(@testSubject, ''), test_template_id = @testTemplateId,
                    test_percent = COALESCE(@testPercent, test_percent), test_hours = COALESCE(@testHours, test_hours), test_by = COALESCE(@testBy, test_by)
                WHERE id = @id AND state = 'Draft'
                """, new
            {
                id, input.Name, input.TemplateId, input.Audience, input.SegmentId, input.TrackOpens, input.TrackClicks,
                testKind = input.Test?.Kind, testSubject = input.Test?.Subject, testTemplateId = input.Test?.TemplateId,
                testPercent = input.Test?.Percent, testHours = input.Test?.WaitHours, testBy = input.Test?.WinnerBy,
            }, cancellationToken: ct));
            return rows > 0 ? MarketingWriteResult.Ok : await MissingOrInUseAsync(conn, id, ct);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation) { return MarketingWriteResult.NotFound; }
    }

    public async Task<MarketingWriteResult> DeleteDraftAsync(Guid id, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        var rows = await conn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM marketing_mailings WHERE id = @id AND state = 'Draft'", new { id }, cancellationToken: ct));
        return rows > 0 ? MarketingWriteResult.Ok : await MissingOrInUseAsync(conn, id, ct);
    }

    public async Task<(MarketingWriteResult Result, Guid Id)> CreateResendAsync(Guid sourceId, Guid userId, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        try
        {
            var id = await conn.ExecuteScalarAsync<Guid?>(new CommandDefinition("""
                INSERT INTO marketing_mailings (name, template_id, audience, resend_of_id, track_opens, track_clicks, created_by_user_id)
                SELECT left(g.name, 90) || ' (again)',
                       CASE WHEN g.test_kind = 'Template' AND g.test_winner = 'B' THEN g.test_template_id ELSE g.template_id END, 'Resend', g.id, g.track_opens, g.track_clicks, @userId
                FROM marketing_mailings g
                WHERE g.id = @sourceId AND g.state = 'Completed' AND g.track_clicks AND g.resend_of_id IS NULL
                RETURNING id
                """, new { sourceId, userId }, cancellationToken: ct));
            return id is { } created ? (MarketingWriteResult.Ok, created) : (MarketingWriteResult.NotFound, Guid.Empty);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation) { return (MarketingWriteResult.InUse, Guid.Empty); }
    }

    private static async Task<MarketingWriteResult> MissingOrInUseAsync(NpgsqlConnection conn, Guid id, CancellationToken ct)
        => await conn.ExecuteScalarAsync<bool>(new CommandDefinition(
            "SELECT EXISTS (SELECT 1 FROM marketing_mailings WHERE id = @id)", new { id }, cancellationToken: ct))
            ? MarketingWriteResult.InUse : MarketingWriteResult.NotFound;

    // ---- audience and confirming ---------------------------------------------

    public async Task<MarketingAudienceCount> CountAudienceAsync(MarketingTagRules rules, Guid categoryId, CancellationToken ct)
    {
        var p = MarketingSql.RuleParameters(rules);
        p.Add("categoryId", categoryId);
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        var (total, blocked, reachable) = await conn.QuerySingleAsync<(int, int, int)>(new CommandDefinition($"""
            SELECT count(*)::int,
                   (count(*) FILTER (WHERE EXISTS (SELECT 1 FROM marketing_suppressions b WHERE b.email = s.email)))::int,
                   (count(*) FILTER (WHERE {MarketingSql.ReachableForCategory}))::int
            FROM marketing_subscribers s JOIN marketing_categories c ON c.id = @categoryId
            WHERE {MarketingSql.MatchesRules}
            """, p, cancellationToken: ct));
        return new MarketingAudienceCount(total, blocked, total - blocked - reachable, reachable);
    }

    public async Task<(MarketingConfirmResult Result, int Recipients)> ConfirmAsync(Guid id, MarketingContent content, string audienceLabel,
        MarketingTagRules rules, MarketingTracking tracking, DateTime? scheduledUtc, int confirmedRecipients, int threshold, Guid userId,
        CancellationToken ct, MarketingFrozenTest? test = null)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        // The guarded UPDATE takes the row lock: two clicks start one mailing.
        var started = await conn.ExecuteAsync(new CommandDefinition("""
            UPDATE marketing_mailings
            SET state = 'Active', subject = @Subject, preheader = @Preheader, category_id = @CategoryId, design = @design::jsonb,
                audience_label = @audienceLabel, track_opens = @Opens, track_clicks = @Clicks,
                scheduled_utc = @scheduledUtc, confirmed_utc = now(), sent_by_user_id = @userId, updated_utc = now(),
                test_kind = CASE WHEN @test THEN test_kind END, subject_b = @subjectB, preheader_b = @preheaderB, design_b = @designB::jsonb
            WHERE id = @id AND state = 'Draft'
            """, new
        {
            test = test is not null, subjectB = test?.VersionB.Subject ?? "", preheaderB = test?.VersionB.Preheader ?? "",
            designB = test is null ? null : JsonSerializer.Serialize(test.VersionB.Design, MarketingTemplateRepository.Json),
            id, content.Subject, content.Preheader, content.CategoryId, audienceLabel, scheduledUtc, userId, tracking.Opens, tracking.Clicks,
            design = JsonSerializer.Serialize(content.Design, MarketingTemplateRepository.Json),
        }, tx, cancellationToken: ct));
        if (started == 0) return (MarketingConfirmResult.NotDraft, 0);

        var p = MarketingSql.RuleParameters(rules);
        p.Add("id", id);
        p.Add("categoryId", content.CategoryId);
        var recipients = await conn.ExecuteAsync(new CommandDefinition($"""
            INSERT INTO marketing_messages (mailing_id, subscriber_id, email)
            SELECT @id, s.id, s.email
            FROM marketing_subscribers s JOIN marketing_categories c ON c.id = @categoryId
            WHERE {MarketingSql.MatchesRules} AND {MarketingSql.ReachableForCategory}
            """, p, tx, cancellationToken: ct));

        // Leaving without a commit rolls everything back: still a draft.
        if (recipients == 0) return (MarketingConfirmResult.Empty, 0);
        if (recipients > threshold && recipients != confirmedRecipients) return (MarketingConfirmResult.CountChanged, recipients);
        if (test is not null)
            // Chance decides who gets which version; the rest waits for the winner.
            await conn.ExecuteAsync(new CommandDefinition("""
                UPDATE marketing_messages m SET variant = CASE WHEN r.n % 2 = 1 THEN 'A' ELSE 'B' END, in_test = TRUE
                FROM (SELECT id, row_number() OVER (ORDER BY random()) AS n FROM marketing_messages WHERE mailing_id = @id) r
                WHERE m.id = r.id AND r.n <= @size
                """, new { id, size = TestSize(recipients, test.Percent) }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return (MarketingConfirmResult.Ok, recipients);
    }

    /// An even number, so both versions get as many; everyone at 100%.
    public static int TestSize(int recipients, int percent)
        => percent >= 100 ? recipients : Math.Min(recipients, Math.Max(2, (int)Math.Round(recipients * percent / 200.0, MidpointRounding.AwayFromZero) * 2));

    // ---- state ----------------------------------------------------------------

    public Task<bool> PauseAsync(Guid id, string code, string reason, CancellationToken ct) => ChangeAsync("""
        UPDATE marketing_mailings SET state = 'Paused', paused_code = @code, paused_reason = @reason, updated_utc = now()
        WHERE id = @id AND state = 'Active'
        """, new { id, code, reason }, ct);

    public async Task<IReadOnlyList<Guid>> PauseAllAsync(string code, string reason, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return (await conn.QueryAsync<Guid>(new CommandDefinition("""
            UPDATE marketing_mailings SET state = 'Paused', paused_code = @code, paused_reason = @reason, updated_utc = now()
            WHERE state = 'Active' RETURNING id
            """, new { code, reason }, cancellationToken: ct))).AsList();
    }

    public async Task<bool> ResumeAsync(Guid id, Guid userId, CancellationToken ct)
    {
        // resumed_utc restarts the count of undeliverable mails, otherwise the
        // next one would pause the mailing again at once.
        if (!await ChangeAsync("""
            UPDATE marketing_mailings
            SET state = 'Active', paused_code = NULL, paused_reason = '', resumed_utc = now(), consecutive_failures = 0,
                sent_by_user_id = @userId, updated_utc = now()
            WHERE id = @id AND state = 'Paused'
            """, new { id, userId }, ct)) return false;
        await ChangeAsync("UPDATE marketing_mailbox_state SET consecutive_holds = 0", new { }, ct);
        return true;
    }

    public async Task<bool> CancelAsync(Guid id, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var changed = await conn.ExecuteAsync(new CommandDefinition("""
            UPDATE marketing_mailings SET state = 'Cancelled', completed_utc = now(), paused_code = NULL, paused_reason = '', updated_utc = now()
            WHERE id = @id AND state IN ('Active','Paused')
            """, new { id }, tx, cancellationToken: ct));
        if (changed == 0) return false;
        await conn.ExecuteAsync(new CommandDefinition(
            "UPDATE marketing_messages SET state = 'Cancelled' WHERE mailing_id = @id AND state = 'Queued'", new { id }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<int> RetryAsync(Guid id, Guid userId, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var state = await conn.ExecuteScalarAsync<string?>(new CommandDefinition(
            "SELECT state FROM marketing_mailings WHERE id = @id FOR UPDATE", new { id }, tx, cancellationToken: ct));
        if (state is not (MarketingMailingStates.Active or MarketingMailingStates.Paused or MarketingMailingStates.Completed)) return 0;
        var rows = await conn.ExecuteAsync(new CommandDefinition("""
            UPDATE marketing_messages
            SET state = 'Queued', attempts = 0, last_error = '', sent_utc = NULL, graph_message_id = NULL, internet_message_id = NULL,
                bounce_kind = NULL, bounce_status = NULL, bounced_utc = NULL
            WHERE mailing_id = @id AND (state = 'Failed' OR (state = 'Sent' AND bounce_kind = 'Sender'))
            """, new { id }, tx, cancellationToken: ct));
        if (rows > 0)
            await conn.ExecuteAsync(new CommandDefinition("""
                UPDATE marketing_mailings
                SET state = CASE WHEN state = 'Completed' THEN 'Active' ELSE state END, completed_utc = NULL,
                    consecutive_failures = 0, sent_by_user_id = @userId, updated_utc = now()
                WHERE id = @id
                """, new { id, userId }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return rows;
    }

    public async Task<IReadOnlyList<(Guid Id, string Name)>> CompleteSettledAsync(CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return (await conn.QueryAsync<(Guid, string)>(new CommandDefinition("""
            UPDATE marketing_mailings g SET state = 'Completed', completed_utc = now(), updated_utc = now()
            WHERE g.state = 'Active'
              AND NOT EXISTS (SELECT 1 FROM marketing_messages m WHERE m.mailing_id = g.id AND m.state IN ('Queued','Sending'))
            RETURNING g.id, g.name
            """, cancellationToken: ct))).AsList();
    }

    private async Task<bool> ChangeAsync(string sql, object args, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteAsync(new CommandDefinition(sql, args, cancellationToken: ct)) > 0;
    }

    // ---- recipients -------------------------------------------------------------

    /// Fixed predicates; the filter itself never reaches the SQL.
    private static string FilterSql(string filter) => filter switch
    {
        "sent" => "m.state = 'Sent' AND m.bounced_utc IS NULL",
        "waiting" => "m.state IN ('Queued','Sending')",
        "undelivered" => "m.bounced_utc IS NOT NULL",
        "failed" => "m.state = 'Failed'",
        "skipped" => "m.state IN ('Skipped','Cancelled')",
        "replied" => "m.replied_utc IS NOT NULL",
        "opened" => "(m.opened_utc IS NOT NULL OR m.clicked_utc IS NOT NULL)",
        "clicked" => "m.clicked_utc IS NOT NULL",
        "requested" => "q.id IS NOT NULL",
        "autoreply" => "m.auto_replied_utc IS NOT NULL",
        _ => "TRUE",
    };

    public async Task<(IReadOnlyList<MarketingMailingRecipient> Items, int Total)> ListRecipientsAsync(
        Guid id, string filter, string? search, int page, int pageSize, CancellationToken ct)
    {
        var where = $"""
            FROM marketing_messages m
            LEFT JOIN marketing_subscribers s ON s.id = m.subscriber_id
            LEFT JOIN tickets t ON t.id = m.reply_ticket_id
            LEFT JOIN LATERAL (
                SELECT k.id, k.number FROM marketing_ticket_requests r JOIN tickets k ON k.id = r.ticket_id
                WHERE r.message_id = m.id ORDER BY r.created_utc LIMIT 1) q ON TRUE
            WHERE m.mailing_id = @id AND {FilterSql(filter)}
              AND (@search::text IS NULL OR lower(m.email::text) LIKE @search OR s.search_text LIKE @search)
            """;
        var p = new
        {
            id,
            search = string.IsNullOrWhiteSpace(search) ? null : MarketingSql.Contains(search),
            limit = pageSize,
            offset = (page - 1) * pageSize,
        };
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        var total = await conn.ExecuteScalarAsync<int>(new CommandDefinition($"SELECT count(*)::int {where}", p, cancellationToken: ct));
        var items = await conn.QueryAsync<MarketingMailingRecipient>(new CommandDefinition($"""
            SELECT m.id AS Id, m.email::text AS Email, trim(COALESCE(s.first_name, '') || ' ' || COALESCE(s.last_name, '')) AS Name,
                   m.state AS State, m.skip_reason AS SkipReason, m.last_error AS LastError, m.sent_utc AS SentUtc,
                   m.bounce_kind AS BounceKind, m.bounce_status AS BounceStatus, m.replied_utc AS RepliedUtc,
                   m.auto_replied_utc AS AutoRepliedUtc, m.reply_ticket_id AS ReplyTicketId, t.number AS ReplyTicketNumber,
                   m.variant AS Variant, m.opened_utc AS OpenedUtc, m.clicked_utc AS ClickedUtc, q.id AS RequestTicketId, q.number AS RequestTicketNumber
            {where}
            ORDER BY m.email, m.id LIMIT @limit OFFSET @offset
            """, p, cancellationToken: ct));
        return (items.AsList(), total);
    }
}
