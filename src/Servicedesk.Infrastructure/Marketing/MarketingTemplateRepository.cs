using System.Text.Json;
using System.Text.Json.Serialization;
using Dapper;
using Npgsql;

namespace Servicedesk.Infrastructure.Marketing;

public sealed class MarketingTemplateSummary
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public Guid? CategoryId { get; set; }
    public DateTime UpdatedUtc { get; set; }
    public string? UpdatedBy { get; set; }
}

public sealed record MarketingTemplate(Guid Id, string Name, int Version, MarketingContent Content);

public sealed class MarketingImage
{
    public Guid Id { get; set; }
    public string ContentHash { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string MimeType { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
}

/// Mail templates and the images used in them.
public interface IMarketingTemplateRepository
{
    Task<IReadOnlyList<MarketingTemplateSummary>> ListAsync(CancellationToken ct);
    Task<MarketingTemplate?> GetAsync(Guid id, CancellationToken ct);
    /// NotFound = the category no longer exists.
    Task<(MarketingWriteResult Result, Guid Id)> CreateAsync(string name, MarketingContent content, Guid userId, CancellationToken ct);
    /// Conflict when <paramref name="version"/> is not the stored one: someone
    /// else saved in the meantime. Returns the new version.
    Task<(MarketingWriteResult Result, int Version)> UpdateAsync(Guid id, int version, string name, MarketingContent content, Guid userId, CancellationToken ct);
    Task<bool> DeleteAsync(Guid id, CancellationToken ct);

    Task<Guid> AddImageAsync(string contentHash, long sizeBytes, string mimeType, string fileName, CancellationToken ct);
    /// Only images uploaded for Marketing; any other attachment id is left out.
    Task<IReadOnlyList<MarketingImage>> GetImagesAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct);
    /// The newest images, the same picture once.
    Task<IReadOnlyList<MarketingImage>> ListImagesAsync(int limit, CancellationToken ct);
}

public sealed class MarketingTemplateRepository : IMarketingTemplateRepository
{
    /// How a design is stored; mailings store theirs the same way.
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly NpgsqlDataSource _dataSource;

    public MarketingTemplateRepository(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public async Task<IReadOnlyList<MarketingTemplateSummary>> ListAsync(CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return (await conn.QueryAsync<MarketingTemplateSummary>(new CommandDefinition("""
            SELECT t.id AS Id, t.name::text AS Name, t.subject AS Subject, t.category_id AS CategoryId,
                   t.updated_utc AS UpdatedUtc, u.email::text AS UpdatedBy
            FROM marketing_templates t LEFT JOIN users u ON u.id = t.updated_by_user_id
            ORDER BY t.updated_utc DESC, t.id
            """, cancellationToken: ct))).AsList();
    }

    public async Task<MarketingTemplate?> GetAsync(Guid id, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<Row>(new CommandDefinition("""
            SELECT id AS Id, name::text AS Name, version AS Version, subject AS Subject, preheader AS Preheader,
                   category_id AS CategoryId, design::text AS Design
            FROM marketing_templates WHERE id = @id
            """, new { id }, cancellationToken: ct));
        return row is null ? null : new MarketingTemplate(row.Id, row.Name, row.Version,
            new MarketingContent(row.Subject, row.Preheader, row.CategoryId, JsonSerializer.Deserialize<MarketingDesign>(row.Design, Json)!));
    }

    public async Task<(MarketingWriteResult Result, Guid Id)> CreateAsync(string name, MarketingContent content, Guid userId, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        try
        {
            var id = await conn.ExecuteScalarAsync<Guid>(new CommandDefinition("""
                INSERT INTO marketing_templates (name, subject, preheader, category_id, design, created_by_user_id, updated_by_user_id)
                VALUES (@name, @Subject, @Preheader, @CategoryId, @design::jsonb, @userId, @userId) RETURNING id
                """, Params(Guid.Empty, 0, name, content, userId), cancellationToken: ct));
            return (MarketingWriteResult.Ok, id);
        }
        catch (PostgresException ex) when (Refused(ex) is not null) { return (Refused(ex)!.Value, Guid.Empty); }
    }

    public async Task<(MarketingWriteResult Result, int Version)> UpdateAsync(Guid id, int version, string name,
        MarketingContent content, Guid userId, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        try
        {
            var next = await conn.ExecuteScalarAsync<int?>(new CommandDefinition("""
                UPDATE marketing_templates
                SET name = @name, subject = @Subject, preheader = @Preheader, category_id = @CategoryId, design = @design::jsonb,
                    updated_by_user_id = @userId, updated_utc = now(), version = version + 1
                WHERE id = @id AND version = @version RETURNING version
                """, Params(id, version, name, content, userId), cancellationToken: ct));
            if (next is { } v) return (MarketingWriteResult.Ok, v);
            var exists = await conn.ExecuteScalarAsync<bool>(new CommandDefinition(
                "SELECT EXISTS (SELECT 1 FROM marketing_templates WHERE id = @id)", new { id }, cancellationToken: ct));
            return (exists ? MarketingWriteResult.Conflict : MarketingWriteResult.NotFound, 0);
        }
        catch (PostgresException ex) when (Refused(ex) is not null) { return (Refused(ex)!.Value, 0); }
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM marketing_templates WHERE id = @id", new { id }, cancellationToken: ct)) > 0;
    }

    public async Task<Guid> AddImageAsync(string contentHash, long sizeBytes, string mimeType, string fileName, CancellationToken ct)
    {
        // Self-owned, like compose-template images: a copied template keeps
        // using the same image, so no single template owns it.
        var id = Guid.NewGuid();
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition("""
            INSERT INTO attachments (id, content_hash, size_bytes, mime_type, original_filename, owner_kind, owner_id, is_inline, processing_state)
            VALUES (@id, @contentHash, @sizeBytes, @mimeType, @fileName, 'MarketingImage', @id, FALSE, 'Ready')
            """, new { id, contentHash, sizeBytes, mimeType, fileName }, cancellationToken: ct));
        return id;
    }

    public async Task<IReadOnlyList<MarketingImage>> GetImagesAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return (await conn.QueryAsync<MarketingImage>(new CommandDefinition("""
            SELECT id AS Id, content_hash AS ContentHash, size_bytes AS SizeBytes, mime_type AS MimeType, original_filename AS FileName
            FROM attachments
            WHERE id = ANY(@ids) AND owner_kind = 'MarketingImage' AND processing_state = 'Ready' AND content_hash IS NOT NULL
            """, new { ids = ids.ToArray() }, cancellationToken: ct))).AsList();
    }

    public async Task<IReadOnlyList<MarketingImage>> ListImagesAsync(int limit, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        return (await conn.QueryAsync<MarketingImage>(new CommandDefinition("""
            SELECT Id, ContentHash, SizeBytes, MimeType, FileName FROM (
                SELECT DISTINCT ON (content_hash) id AS Id, content_hash AS ContentHash, size_bytes AS SizeBytes, mime_type AS MimeType,
                       original_filename AS FileName, created_utc
                FROM attachments
                WHERE owner_kind = 'MarketingImage' AND processing_state = 'Ready' AND content_hash IS NOT NULL
                ORDER BY content_hash, created_utc DESC) i
            ORDER BY created_utc DESC, Id LIMIT @limit
            """, new { limit }, cancellationToken: ct))).AsList();
    }

    private static object Params(Guid id, int version, string name, MarketingContent content, Guid userId) => new
    {
        id,
        version,
        name,
        content.Subject,
        content.Preheader,
        content.CategoryId,
        design = JsonSerializer.Serialize(content.Design, Json),
        userId,
    };

    private static MarketingWriteResult? Refused(PostgresException ex) => ex.SqlState switch
    {
        PostgresErrorCodes.UniqueViolation => MarketingWriteResult.NameTaken,
        PostgresErrorCodes.ForeignKeyViolation => MarketingWriteResult.NotFound,
        _ => null,
    };

    private sealed class Row
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public int Version { get; set; }
        public string Subject { get; set; } = string.Empty;
        public string Preheader { get; set; } = string.Empty;
        public Guid? CategoryId { get; set; }
        public string Design { get; set; } = string.Empty;
    }
}
