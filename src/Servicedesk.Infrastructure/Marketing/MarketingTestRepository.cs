using Dapper;
using Npgsql;

namespace Servicedesk.Infrastructure.Marketing;

public static class MarketingTestKinds
{
    /// Version B has another subject line.
    public const string Subject = "Subject";
    /// Version B is another template.
    public const string Template = "Template";
}

public static class MarketingTestWinners
{
    public const string Clicks = "Clicks";
    public const string Opens = "Opens";
}

/// The A/B test of a mailing. Version A is the mailing's own template.
/// <paramref name="Percent"/> of the recipients get the test, half of them each
/// version; 100 = everyone, and then there is no winner to send. Otherwise the
/// better version goes to the rest, <paramref name="WaitHours"/> after the last test mail.
public sealed record MarketingTestInput(string Kind, string Subject, Guid? TemplateId, int Percent, int WaitHours, string WinnerBy)
{
    public const int MinPercent = 10;
    public const int MaxWaitHours = 168;
}

/// Version B as it is frozen on confirming.
public sealed record MarketingFrozenTest(MarketingContent VersionB, int Percent);

/// The test mails of one version. A click counts as an open.
public sealed class MarketingTestResult
{
    public string Version { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public int Recipients { get; set; }
    /// Sent and not returned as undeliverable.
    public int Delivered { get; set; }
    public int Opened { get; set; }
    public int Clicked { get; set; }
    public int Replied { get; set; }
    public int Requested { get; set; }
}

/// <paramref name="Held"/> = recipients who wait for the winner;
/// <paramref name="DecideUtc"/> is known once every test mail is out.
public sealed record MarketingTestState(IReadOnlyList<MarketingTestResult> Versions, int Held, int TestOpen, DateTime? DecideUtc);

/// A/B tests of mailings: which version wins, and the rest after that.
/// A recipient without a version (variant NULL) is held back by the outbox.
public interface IMarketingTestRepository
{
    Task<MarketingTestState> GetStateAsync(Guid mailingId, CancellationToken ct);
    /// Picks the winner of every test that is due and releases the rest.
    Task<IReadOnlyList<(Guid Id, string Name, string Winner)>> DecideDueAsync(CancellationToken ct);
    /// A person decides now. False = no open test.
    Task<bool> ChooseAsync(Guid mailingId, string version, CancellationToken ct);
}

public sealed class MarketingTestRepository : IMarketingTestRepository
{
    private readonly NpgsqlDataSource _dataSource;

    public MarketingTestRepository(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public async Task<MarketingTestState> GetStateAsync(Guid mailingId, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        var versions = (await conn.QueryAsync<MarketingTestResult>(new CommandDefinition("""
            SELECT v.version AS Version, CASE WHEN v.version = 'B' THEN g.subject_b ELSE g.subject END AS Subject,
                   count(m.id)::int AS Recipients,
                   (count(m.id) FILTER (WHERE m.state = 'Sent' AND m.bounced_utc IS NULL))::int AS Delivered,
                   (count(m.id) FILTER (WHERE m.opened_utc IS NOT NULL OR m.clicked_utc IS NOT NULL))::int AS Opened,
                   (count(m.id) FILTER (WHERE m.clicked_utc IS NOT NULL))::int AS Clicked,
                   (count(m.id) FILTER (WHERE m.replied_utc IS NOT NULL))::int AS Replied,
                   (count(m.id) FILTER (WHERE EXISTS (
                        SELECT 1 FROM marketing_ticket_requests r WHERE r.message_id = m.id AND r.ticket_id IS NOT NULL)))::int AS Requested
            FROM marketing_mailings g
            CROSS JOIN (VALUES ('A'), ('B')) AS v(version)
            LEFT JOIN marketing_messages m ON m.mailing_id = g.id AND m.in_test AND m.variant = v.version
            WHERE g.id = @mailingId AND g.test_kind IS NOT NULL
            GROUP BY v.version, g.subject, g.subject_b ORDER BY v.version
            """, new { mailingId }, cancellationToken: ct))).AsList();
        var (held, open, decide) = await conn.QuerySingleAsync<(int, int, DateTime?)>(new CommandDefinition("""
            SELECT (count(*) FILTER (WHERE m.variant IS NULL AND m.state = 'Queued'))::int,
                   (count(*) FILTER (WHERE m.in_test AND m.state IN ('Queued','Sending')))::int,
                   CASE WHEN count(*) FILTER (WHERE m.in_test AND m.state IN ('Queued','Sending')) = 0
                        THEN max(m.sent_utc) FILTER (WHERE m.in_test) + make_interval(hours => max(g.test_hours)) END
            FROM marketing_messages m JOIN marketing_mailings g ON g.id = m.mailing_id
            WHERE m.mailing_id = @mailingId
            """, new { mailingId }, cancellationToken: ct));
        return new MarketingTestState(versions, held, open, decide);
    }

    public async Task<IReadOnlyList<(Guid Id, string Name, string Winner)>> DecideDueAsync(CancellationToken ct)
    {
        // A share, not a number: more mails of one version may have bounced.
        // Version A keeps a draw. Without one sent test mail A goes out at once.
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return (await conn.QueryAsync<(Guid, string, string)>(new CommandDefinition("""
            WITH score AS (
                SELECT g.id,
                       count(*) FILTER (WHERE m.variant = 'A' AND x.good)::numeric / NULLIF(count(*) FILTER (WHERE m.variant = 'A' AND x.delivered), 0) AS a,
                       count(*) FILTER (WHERE m.variant = 'B' AND x.good)::numeric / NULLIF(count(*) FILTER (WHERE m.variant = 'B' AND x.delivered), 0) AS b
                FROM marketing_mailings g
                JOIN marketing_messages m ON m.mailing_id = g.id
                CROSS JOIN LATERAL (
                    SELECT m.in_test AND m.state = 'Sent' AND m.bounced_utc IS NULL AS delivered,
                           m.in_test AND m.state = 'Sent' AND m.bounced_utc IS NULL
                               AND (m.clicked_utc IS NOT NULL OR (g.test_by = 'Opens' AND m.opened_utc IS NOT NULL)) AS good) x
                WHERE g.state = 'Active' AND g.test_kind IS NOT NULL AND g.test_winner IS NULL
                GROUP BY g.id
                HAVING count(*) FILTER (WHERE m.variant IS NULL AND m.state = 'Queued') > 0
                   AND count(*) FILTER (WHERE m.in_test AND m.state IN ('Queued','Sending')) = 0
                   AND COALESCE(max(m.sent_utc) FILTER (WHERE m.in_test), '-infinity') <= now() - make_interval(hours => g.test_hours)
            ),
            decided AS (
                UPDATE marketing_mailings g
                SET test_winner = CASE WHEN COALESCE(s.b, 0) > COALESCE(s.a, 0) THEN 'B' ELSE 'A' END, test_decided_utc = now(), updated_utc = now()
                FROM score s WHERE g.id = s.id AND g.state = 'Active' AND g.test_winner IS NULL
                  AND COALESCE(g.scheduled_utc, '-infinity') <= now()
                RETURNING g.id, g.name, g.test_winner
            ),
            released AS (
                UPDATE marketing_messages m SET variant = d.test_winner
                FROM decided d WHERE m.mailing_id = d.id AND m.variant IS NULL
            )
            SELECT id, name, test_winner FROM decided
            """, cancellationToken: ct))).AsList();
    }

    public async Task<bool> ChooseAsync(Guid mailingId, string version, CancellationToken ct)
    {
        // Test mails that still wait get the chosen version too, and so no
        // longer belong to the test.
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteScalarAsync<Guid?>(new CommandDefinition("""
            WITH decided AS (
                UPDATE marketing_mailings g SET test_winner = @version, test_decided_utc = now(), updated_utc = now()
                WHERE g.id = @mailingId AND g.state IN ('Active','Paused') AND g.test_kind IS NOT NULL AND g.test_winner IS NULL
                  AND EXISTS (SELECT 1 FROM marketing_messages m WHERE m.mailing_id = g.id AND m.variant IS NULL AND m.state = 'Queued')
                RETURNING g.id
            ),
            released AS (
                UPDATE marketing_messages m SET variant = @version, in_test = FALSE
                FROM decided d WHERE m.mailing_id = d.id AND m.state = 'Queued'
            )
            SELECT id FROM decided
            """, new { mailingId, version }, cancellationToken: ct)) is not null;
    }
}
