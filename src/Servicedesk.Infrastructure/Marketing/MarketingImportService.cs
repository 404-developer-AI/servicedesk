using Dapper;
using Npgsql;

namespace Servicedesk.Infrastructure.Marketing;

public static class MarketingImportTargets
{
    /// Adds the rows to the address list.
    public const string Addresses = "Addresses";
    /// Only records that these addresses unsubscribed (from all marketing)
    /// elsewhere, e.g. Mailchimp's "unsubscribed" export.
    public const string OptOuts = "OptOuts";
}

public sealed record MarketingImportOptions(
    string Target, MarketingImportMapping Mapping, string ConsentBasis, string ConsentNote,
    IReadOnlyList<Guid> TagIds, bool OverwriteExisting);

public sealed record MarketingImportIssue(int Line, string Value, string Reason);

public sealed record MarketingImportReport(
    int Rows, int Added, int Existing, int Duplicates, int Invalid,
    int AlreadyOptedOut, int AlreadyBlocked, int NewTags, IReadOnlyList<MarketingImportIssue> Issues);

/// Imports a CSV into the address list. The preview is the same run, rolled
/// back, so it can never promise something the import does not do. An import
/// never removes an opt-out or a block, and never replaces how an existing
/// address gave its consent.
public interface IMarketingImportService
{
    Task<MarketingImportReport> RunAsync(MarketingCsvFile file, MarketingImportOptions options, Guid userId, bool dryRun, CancellationToken ct);
}

public sealed class MarketingImportService : IMarketingImportService
{
    public const int MaxIssuesReturned = 200;
    public const int MaxNameLength = 200;
    public const int MaxTagLength = 60;
    private const int MaxTagsPerRow = 50;

    private readonly NpgsqlDataSource _dataSource;

    public MarketingImportService(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    internal sealed record Entry(string Email, string FirstName, string LastName, string CompanyName, IReadOnlyList<string> Tags);

    internal sealed record Prepared(IReadOnlyList<Entry> Entries, int Duplicates, int Invalid, IReadOnlyList<MarketingImportIssue> Issues);

    /// Validates and de-duplicates the rows; the first row of an address wins.
    internal static Prepared Prepare(MarketingCsvFile file, MarketingImportMapping map)
    {
        var entries = new List<Entry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var issues = new List<MarketingImportIssue>();
        int duplicates = 0, invalid = 0;

        foreach (var row in file.Rows)
        {
            string Cell(int? index) => index is { } i && i >= 0 && i < row.Cells.Count ? row.Cells[i] : string.Empty;
            string Clip(string value) => value.Length > MaxNameLength ? value[..MaxNameLength] : value;
            void Issue(string value, string reason)
            {
                if (issues.Count < MaxIssuesReturned)
                    issues.Add(new MarketingImportIssue(row.Line, value.Length > 100 ? value[..100] + "…" : value, reason));
            }

            var raw = Cell(map.Email);
            if (MarketingEmail.Normalize(raw) is not { } email)
            {
                invalid++;
                Issue(raw, raw.Length == 0 ? "No e-mail address" : "Not a valid e-mail address");
                continue;
            }
            if (!seen.Add(email))
            {
                duplicates++;
                Issue(email, "Already earlier in this file");
                continue;
            }
            entries.Add(new Entry(email, Clip(Cell(map.FirstName)), Clip(Cell(map.LastName)), Clip(Cell(map.CompanyName)), SplitTags(Cell(map.Tags))));
        }
        return new Prepared(entries, duplicates, invalid, issues);
    }

    /// "a, b", "a;b" or Mailchimp's "\"a\",\"b\"".
    internal static IReadOnlyList<string> SplitTags(string cell) => cell
        .Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries)
        .Select(t => t.Trim().Trim('"').Trim())
        .Where(t => t.Length is > 0 and <= MaxTagLength)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Take(MaxTagsPerRow)
        .ToList();

    public async Task<MarketingImportReport> RunAsync(
        MarketingCsvFile file, MarketingImportOptions options, Guid userId, bool dryRun, CancellationToken ct)
    {
        var prepared = Prepare(file, options.Mapping);
        var emails = prepared.Entries.Select(e => e.Email).ToArray();

        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        var (optedOut, blocked) = await conn.QuerySingleAsync<(int, int)>(new CommandDefinition("""
            SELECT (SELECT count(DISTINCT o.email)::int FROM marketing_opt_outs o WHERE o.email = ANY(@emails::citext[])),
                   (SELECT count(*)::int FROM marketing_suppressions b WHERE b.email = ANY(@emails::citext[]))
            """, new { emails }, tx, cancellationToken: ct));

        var (added, newTags) = options.Target == MarketingImportTargets.OptOuts
            ? (await ImportOptOutsAsync(conn, tx, emails, userId, ct), 0)
            : await ImportAddressesAsync(conn, tx, prepared.Entries, options, userId, ct);

        if (dryRun) await tx.RollbackAsync(ct);
        else await tx.CommitAsync(ct);

        return new MarketingImportReport(file.Rows.Count, added, emails.Length - added, prepared.Duplicates,
            prepared.Invalid, optedOut, blocked, newTags, prepared.Issues);
    }

    private static Task<int> ImportOptOutsAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string[] emails, Guid userId, CancellationToken ct)
        => conn.ExecuteAsync(new CommandDefinition("""
            INSERT INTO marketing_opt_outs (email, category_id, source, created_by_user_id)
            SELECT e, NULL, 'Import', @userId FROM unnest(@emails) AS e
            ON CONFLICT DO NOTHING
            """, new { emails, userId }, tx, cancellationToken: ct));

    private static async Task<(int Added, int NewTags)> ImportAddressesAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, IReadOnlyList<Entry> entries, MarketingImportOptions options, Guid userId, CancellationToken ct)
    {
        // An empty cell never clears a stored value; consent and source of an
        // existing address stay as first recorded.
        var rows = await conn.QueryAsync<bool>(new CommandDefinition("""
            INSERT INTO marketing_subscribers AS s
                (email, first_name, last_name, company_name, consent_basis, consent_note, source, created_by_user_id)
            SELECT x.email, x.first_name, x.last_name, x.company_name, @basis, @note, 'Import', @userId
            FROM unnest(@emails, @firstNames, @lastNames, @companies) AS x(email, first_name, last_name, company_name)
            ON CONFLICT (email) DO UPDATE SET
                first_name   = CASE WHEN EXCLUDED.first_name   <> '' AND (@overwrite OR s.first_name   = '') THEN EXCLUDED.first_name   ELSE s.first_name   END,
                last_name    = CASE WHEN EXCLUDED.last_name    <> '' AND (@overwrite OR s.last_name    = '') THEN EXCLUDED.last_name    ELSE s.last_name    END,
                company_name = CASE WHEN EXCLUDED.company_name <> '' AND (@overwrite OR s.company_name = '') THEN EXCLUDED.company_name ELSE s.company_name END,
                updated_utc  = now()
            RETURNING (s.xmax = 0)
            """, new
        {
            emails = entries.Select(e => e.Email).ToArray(),
            firstNames = entries.Select(e => e.FirstName).ToArray(),
            lastNames = entries.Select(e => e.LastName).ToArray(),
            companies = entries.Select(e => e.CompanyName).ToArray(),
            basis = options.ConsentBasis,
            note = options.ConsentNote,
            userId,
            overwrite = options.OverwriteExisting,
        }, tx, cancellationToken: ct));
        var added = rows.Count(isNew => isNew);

        var pairs = entries.SelectMany(e => e.Tags.Select(t => (e.Email, Tag: t))).ToList();
        var newTags = await conn.ExecuteAsync(new CommandDefinition("""
            INSERT INTO marketing_tags (name) SELECT DISTINCT n::citext FROM unnest(@names) AS n
            ON CONFLICT (name) DO NOTHING
            """, new { names = pairs.Select(p => p.Tag).ToArray() }, tx, cancellationToken: ct));

        await conn.ExecuteAsync(new CommandDefinition("""
            INSERT INTO marketing_subscriber_tags (subscriber_id, tag_id)
            SELECT s.id, t.id FROM unnest(@pairEmails, @pairTags) AS x(email, tag)
            JOIN marketing_subscribers s ON s.email = x.email::citext
            JOIN marketing_tags t ON t.name = x.tag::citext
            UNION
            SELECT s.id, t.id FROM marketing_subscribers s CROSS JOIN marketing_tags t
            WHERE s.email = ANY(@emails::citext[]) AND t.id = ANY(@tagIds)
            ON CONFLICT DO NOTHING
            """, new
        {
            pairEmails = pairs.Select(p => p.Email).ToArray(),
            pairTags = pairs.Select(p => p.Tag).ToArray(),
            emails = entries.Select(e => e.Email).ToArray(),
            tagIds = options.TagIds.ToArray(),
        }, tx, cancellationToken: ct));
        return (added, newTags);
    }
}
