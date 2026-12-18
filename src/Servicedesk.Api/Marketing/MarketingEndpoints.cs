using Microsoft.AspNetCore.Mvc;
using Servicedesk.Api.Auth;
using Servicedesk.Infrastructure.Audit;
using Servicedesk.Infrastructure.Marketing;
using Servicedesk.Infrastructure.Settings;

namespace Servicedesk.Api.Marketing;

/// Marketing — a separate address list (ARCHITECTURE.md → Marketing). Staff
/// only, every route behind the per-user Marketing flag (403 when off, admins
/// included). Nothing here reads or creates contacts, companies or tickets.
public static class MarketingEndpoints
{
    private const int MaxPageSize = 200;

    public static IEndpointRouteBuilder MapMarketingEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/marketing")
            .WithTags("Marketing")
            .RequireAuthorization(AuthorizationPolicies.RequireAgent)
            .RequireFeature(UserFeature.Marketing);

        // Agent-readable projection of the settings the page needs.
        group.MapGet("/config", async (ISettingsService settings, IMarketingAiService ai, CancellationToken ct) => Results.Ok(new
        {
            importMaxRows = await settings.GetOrAsync<int>(SettingKeys.Marketing.ImportMaxRows, 5000, ct),
            importMaxFileMb = await settings.GetOrAsync<int>(SettingKeys.Marketing.ImportMaxFileMb, 5, ct),
            maxImagesKb = await settings.GetOrAsync<int>(SettingKeys.Marketing.MaxImagesKb, 1500, ct),
            aiReady = await ai.IsReadyAsync(ct),
            brand = await MarketingBrand.ReadAsync(settings, ct),
        })).WithName("GetMarketingConfig");

        group.MapGet("/addresses", List).WithName("ListMarketingAddresses");
        group.MapGet("/addresses/{id:guid}", async (Guid id, IMarketingSubscriberRepository repo, CancellationToken ct) =>
            await repo.GetAsync(id, ct) is { } s ? Results.Ok(s) : Results.NotFound()).WithName("GetMarketingAddress");
        group.MapPost("/addresses", Create).WithName("CreateMarketingAddress");
        group.MapPut("/addresses/{id:guid}", Update).WithName("UpdateMarketingAddress");
        group.MapDelete("/addresses/{id:guid}", async (Guid id, HttpContext http, IMarketingSubscriberRepository repo,
            IAuditLogger audit, CancellationToken ct) =>
        {
            if (!await repo.DeleteAsync(id, ct)) return Results.NotFound();
            await MarketingApi.AuditAsync(audit, http, "marketing.address.deleted", id.ToString(), null, ct);
            return Results.NoContent();
        }).WithName("DeleteMarketingAddress");
        group.MapPost("/addresses/tags", ChangeTags).WithName("ChangeMarketingAddressTags");

        group.MapMarketingAudienceEndpoints();
        group.MapMarketingImportEndpoints();
        group.MapMarketingTemplateEndpoints();
        group.MapMarketingAiEndpoints();
        group.MapMarketingMailingEndpoints();
        group.MapMarketingFormEndpoints();
        app.MapMarketingSignupEndpoints();
        app.MapMarketingPreferenceEndpoints();
        app.MapMarketingLinkEndpoints();
        app.MapMarketingAdminEndpoints();
        return app;
    }

    private static async Task<IResult> List([FromQuery] string? q, [FromQuery] Guid? tagId, [FromQuery] Guid? segmentId,
        [FromQuery] string? status, [FromQuery] int? page, [FromQuery] int? pageSize,
        IMarketingSubscriberRepository repo, IMarketingAudienceRepository audience, CancellationToken ct)
    {
        if (q is { Length: > 200 }) return MarketingApi.BadRequest("The search text is too long.");
        var rules = MarketingTagRules.Everyone;
        if (segmentId is { } sid)
        {
            if (await audience.GetSegmentRulesAsync(sid, ct) is not { } found) return Results.NotFound();
            rules = found;
        }
        if (tagId is { } tid) rules = rules with { All = [.. rules.All, tid] };

        var size = Math.Clamp(pageSize ?? 50, 1, MaxPageSize);
        var current = Math.Clamp(page ?? 1, 1, 100_000);
        var (items, total) = await repo.ListAsync(
            new MarketingSubscriberQuery(q, rules, status ?? MarketingSubscriberStatuses.All, current, size), ct);
        return Results.Ok(new { items, total, page = current, pageSize = size });
    }

    private static async Task<IResult> Create([FromBody] MarketingSubscriberRequest req, HttpContext http,
        IMarketingSubscriberRepository repo, IAuditLogger audit, CancellationToken ct)
    {
        var (error, input) = MarketingApi.Subscriber(req, null);
        if (input is null) return MarketingApi.BadRequest(error!);
        if (await repo.CreateAsync(input, ActorContext.GetUserId(http), ct) is not { } id)
            return Results.Conflict(new { error = "This address is already on the list.", code = "address_exists" });
        await MarketingApi.AuditAsync(audit, http, "marketing.address.created", id.ToString(), new { input.ConsentBasis }, ct);
        return Results.Ok(new { id });
    }

    private static async Task<IResult> Update(Guid id, [FromBody] MarketingSubscriberRequest req, HttpContext http,
        IMarketingSubscriberRepository repo, IAuditLogger audit, CancellationToken ct)
    {
        if (await repo.GetAsync(id, ct) is not { } existing) return Results.NotFound();
        var (error, input) = MarketingApi.Subscriber(req, existing.Email);
        if (input is null) return MarketingApi.BadRequest(error!);
        if (!await repo.UpdateAsync(id, input, ct)) return Results.NotFound();
        await MarketingApi.AuditAsync(audit, http, "marketing.address.updated", id.ToString(),
            new { previousBasis = existing.ConsentBasis, input.ConsentBasis }, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> ChangeTags([FromBody] MarketingTagChangeRequest req, HttpContext http,
        IMarketingSubscriberRepository repo, IAuditLogger audit, CancellationToken ct)
    {
        var ids = (req.Ids ?? []).Distinct().ToArray();
        if (ids.Length is 0 or > MarketingApi.MaxBulkIds)
            return MarketingApi.BadRequest($"Select 1 to {MarketingApi.MaxBulkIds} addresses.");
        var add = req.AddTagIds ?? [];
        var remove = req.RemoveTagIds ?? [];
        if (MarketingApi.TagIds(add, remove) is { } error) return MarketingApi.BadRequest(error);
        if (add.Length + remove.Length == 0) return MarketingApi.BadRequest("Choose a tag to add or remove.");
        if (add.Intersect(remove).Any()) return MarketingApi.BadRequest("A tag can't be added and removed at once.");

        var updated = await repo.ChangeTagsAsync(ids, add, remove, ct);
        await MarketingApi.AuditAsync(audit, http, "marketing.address.tags_changed", null, new { addresses = updated, add, remove }, ct);
        return Results.Ok(new { updated });
    }
}
