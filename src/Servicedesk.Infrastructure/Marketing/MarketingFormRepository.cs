using System.Text.Json;
using Dapper;
using Npgsql;

namespace Servicedesk.Infrastructure.Marketing;

/// The sign-up forms themselves.
public interface IMarketingFormRepository
{
    Task<IReadOnlyList<MarketingForm>> ListAsync(CancellationToken ct);
    Task<MarketingForm?> GetAsync(Guid id, CancellationToken ct);
    /// Creates (null id) or replaces a form. NotFound also covers a tag or
    /// category that no longer exists.
    Task<(MarketingWriteResult Result, Guid Id)> SaveAsync(Guid? id, MarketingFormInput input, Guid userId, CancellationToken ct);
    /// Confirmed sign-ups stay as proof; links that wait for an answer stop working.
    Task<bool> DeleteAsync(Guid id, CancellationToken ct);
}

public sealed class MarketingFormRepository : IMarketingFormRepository
{
    private const string Select = """
        SELECT f.id AS Id, f.name::text AS Name, f.category_id AS CategoryId, f.ask_name AS AskName, f.ask_company AS AskCompany,
               f.is_active AS IsActive, f.texts::text AS Texts, f.updated_utc AS UpdatedUtc,
               ARRAY(SELECT t.tag_id FROM marketing_form_tags t WHERE t.form_id = f.id) AS TagIds,
               (SELECT count(*)::int FROM marketing_signups s WHERE s.form_id = f.id AND s.state IN ('Queued','Sending','Sent')) AS Waiting,
               (SELECT count(*)::int FROM marketing_signups s WHERE s.form_id = f.id AND s.state = 'Confirmed') AS Confirmed
        FROM marketing_forms f
        """;

    private readonly NpgsqlDataSource _dataSource;

    public MarketingFormRepository(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    internal static MarketingFormTexts ReadTexts(string json) => JsonSerializer.Deserialize<MarketingFormTexts>(json, MarketingTemplateRepository.Json)!;

    public async Task<IReadOnlyList<MarketingForm>> ListAsync(CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return (await conn.QueryAsync<Row>(new CommandDefinition($"{Select} ORDER BY f.name", cancellationToken: ct))).Select(r => r.ToForm()).ToList();
    }

    public async Task<MarketingForm?> GetAsync(Guid id, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return (await conn.QuerySingleOrDefaultAsync<Row>(new CommandDefinition($"{Select} WHERE f.id = @id", new { id }, cancellationToken: ct)))?.ToForm();
    }

    public async Task<(MarketingWriteResult Result, Guid Id)> SaveAsync(Guid? id, MarketingFormInput input, Guid userId, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        var p = new
        {
            id, input.Name, input.CategoryId, input.AskName, input.AskCompany, input.IsActive, userId, tagIds = input.TagIds.Distinct().ToArray(),
            texts = JsonSerializer.Serialize(input.Texts, MarketingTemplateRepository.Json),
        };
        try
        {
            var saved = await conn.ExecuteScalarAsync<Guid?>(new CommandDefinition(id is null
                ? """
                  INSERT INTO marketing_forms (name, category_id, ask_name, ask_company, is_active, texts, created_by_user_id)
                  VALUES (@Name, @CategoryId, @AskName, @AskCompany, @IsActive, @texts::jsonb, @userId) RETURNING id
                  """
                : """
                  UPDATE marketing_forms SET name = @Name, category_id = @CategoryId, ask_name = @AskName, ask_company = @AskCompany,
                         is_active = @IsActive, texts = @texts::jsonb, updated_utc = now()
                  WHERE id = @id RETURNING id
                  """, p, tx, cancellationToken: ct));
            if (saved is not { } formId) return (MarketingWriteResult.NotFound, Guid.Empty);
            await conn.ExecuteAsync(new CommandDefinition("DELETE FROM marketing_form_tags WHERE form_id = @formId", new { formId }, tx, cancellationToken: ct));
            await conn.ExecuteAsync(new CommandDefinition(
                "INSERT INTO marketing_form_tags (form_id, tag_id) SELECT @formId, unnest(@tagIds)", new { formId, p.tagIds }, tx, cancellationToken: ct));
            await tx.CommitAsync(ct);
            return (MarketingWriteResult.Ok, formId);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation) { return (MarketingWriteResult.NameTaken, Guid.Empty); }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation) { return (MarketingWriteResult.NotFound, Guid.Empty); }
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM marketing_signups WHERE form_id = @id AND state IN ('Queued','Sent','Failed')", new { id }, tx, cancellationToken: ct));
        var deleted = await conn.ExecuteAsync(new CommandDefinition("DELETE FROM marketing_forms WHERE id = @id", new { id }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return deleted > 0;
    }

    private sealed class Row
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public Guid CategoryId { get; set; }
        public Guid[] TagIds { get; set; } = [];
        public bool AskName { get; set; }
        public bool AskCompany { get; set; }
        public bool IsActive { get; set; }
        public string Texts { get; set; } = string.Empty;
        public int Waiting { get; set; }
        public int Confirmed { get; set; }
        public DateTime UpdatedUtc { get; set; }

        public MarketingForm ToForm() => new(Id, Name, CategoryId, TagIds, AskName, AskCompany, IsActive, ReadTexts(Texts), Waiting, Confirmed, UpdatedUtc);
    }
}
