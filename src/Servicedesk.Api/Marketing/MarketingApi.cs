using Servicedesk.Api.Auth;
using Servicedesk.Infrastructure.Audit;
using Servicedesk.Infrastructure.Marketing;

namespace Servicedesk.Api.Marketing;

public sealed record MarketingSubscriberRequest(
    string? Email, string? FirstName, string? LastName, string? CompanyName,
    string? ConsentBasis, string? ConsentNote, Guid[]? TagIds);

public sealed record MarketingTagChangeRequest(Guid[]? Ids, Guid[]? AddTagIds, Guid[]? RemoveTagIds);
public sealed record MarketingNameRequest(string? Name);
public sealed record MarketingSegmentRequest(string? Name, string? Description, Guid[]? AnyTagIds, Guid[]? AllTagIds, Guid[]? NoneTagIds);
public sealed record MarketingCategoryRequest(string? Name, string? Description, string? Kind, bool? IsActive);
public sealed record MarketingOptOutRequest(string? Email, Guid? CategoryId);
public sealed record MarketingBlockRequest(string? Email, string? Note);
public sealed record MarketingEmailRequest(string? Email);

/// Shared validation, result mapping and audit of the Marketing endpoints.
internal static class MarketingApi
{
    public const int MaxNameLength = 60;
    public const int MaxDescriptionLength = 500;
    public const int MaxBulkIds = 500;
    private const int MaxTagIds = 200;

    /// Trimmed text, or an error when too long or (if required) empty.
    public static string? Text(string? input, string label, int max, bool required, out string value)
    {
        value = (input ?? string.Empty).Trim();
        if (required && value.Length == 0) return $"{label} is required.";
        if (value.Length > max) return $"{label}: at most {max} characters.";
        return value.Any(char.IsControl) ? $"{label} must be a single line." : null;
    }

    public static string? Consent(string? basis, string? note, out string cleanNote)
        => Text(note, "Consent note", MaxDescriptionLength, required: false, out cleanNote)
           ?? (basis is not null && MarketingConsentBases.All.Contains(basis) ? null : "Choose why this address may be mailed.");

    public static string? TagIds(params Guid[]?[] lists)
        => lists.Any(l => l is { Length: > MaxTagIds }) ? $"At most {MaxTagIds} tags." : null;

    public static (string? Error, MarketingSubscriberInput? Input) Subscriber(MarketingSubscriberRequest req, string? fixedEmail)
    {
        var email = fixedEmail ?? MarketingEmail.Normalize(req.Email);
        if (email is null) return ("Enter a valid e-mail address.", null);
        var error = Text(req.FirstName, "First name", MarketingImportService.MaxNameLength, false, out var first)
            ?? Text(req.LastName, "Last name", MarketingImportService.MaxNameLength, false, out var last)
            ?? Text(req.CompanyName, "Company", MarketingImportService.MaxNameLength, false, out var company)
            ?? Consent(req.ConsentBasis, req.ConsentNote, out var note)
            ?? TagIds(req.TagIds);
        if (error is not null) return (error, null);
        return (null, new MarketingSubscriberInput(email, (req.FirstName ?? "").Trim(), (req.LastName ?? "").Trim(),
            (req.CompanyName ?? "").Trim(), req.ConsentBasis!, (req.ConsentNote ?? "").Trim(), req.TagIds ?? []));
    }

    public static IResult Map(MarketingWriteResult result, string entity, string inUse = "") => result switch
    {
        MarketingWriteResult.Ok => Results.NoContent(),
        MarketingWriteResult.NotFound => Results.NotFound(new { error = $"This {entity} no longer exists. Refresh the page." }),
        MarketingWriteResult.NameTaken => Results.Conflict(new { error = $"There already is a {entity} with this name.", code = "name_taken" }),
        MarketingWriteResult.Conflict => Results.Conflict(new { error = $"Someone else saved this {entity} in the meantime.", code = "version_conflict" }),
        _ => Results.Conflict(new { error = inUse, code = "in_use" }),
    };

    public static IResult BadRequest(string error) => Results.BadRequest(new { error });

    public static Task AuditAsync(IAuditLogger audit, HttpContext http, string eventType, string? target, object? payload, CancellationToken ct)
    {
        var (actor, role) = ActorContext.Resolve(http);
        return audit.LogAsync(new AuditEvent(
            EventType: eventType,
            Actor: actor,
            ActorRole: role,
            Target: target,
            ClientIp: http.Connection.RemoteIpAddress?.ToString(),
            UserAgent: http.Request.Headers.UserAgent.ToString(),
            Payload: payload), ct);
    }
}
