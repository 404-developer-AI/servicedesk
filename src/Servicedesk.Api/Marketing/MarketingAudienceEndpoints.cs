using Microsoft.AspNetCore.Mvc;
using Servicedesk.Api.Auth;
using Servicedesk.Infrastructure.Audit;
using Servicedesk.Infrastructure.Marketing;

namespace Servicedesk.Api.Marketing;

/// Tags, segments, mail categories and the unsubscribed / blocked addresses.
/// Two things need an admin on top of the flag: a Service category (nobody
/// can unsubscribe from it) and lifting an opt-out or a block.
internal static class MarketingAudienceEndpoints
{
    public static RouteGroupBuilder MapMarketingAudienceEndpoints(this RouteGroupBuilder group)
    {
        MapTags(group);
        MapSegments(group);
        MapCategories(group);
        MapExclusions(group);
        return group;
    }

    private static bool IsAdmin(HttpContext http) => ActorContext.GetRole(http.User) == "Admin";

    private static IResult AdminOnly(string error) =>
        Results.Json(new { error, code = "admin_only" }, statusCode: StatusCodes.Status403Forbidden);

    private static void MapTags(RouteGroupBuilder group)
    {
        group.MapGet("/tags", async (IMarketingAudienceRepository repo, CancellationToken ct) =>
            Results.Ok(new { items = await repo.ListTagsAsync(ct) })).WithName("ListMarketingTags");

        group.MapPost("/tags", async ([FromBody] MarketingNameRequest req, HttpContext http,
            IMarketingAudienceRepository repo, IAuditLogger audit, CancellationToken ct) =>
        {
            if (TagName(req.Name, out var name) is { } error) return MarketingApi.BadRequest(error);
            var (result, id) = await repo.CreateTagAsync(name, ct);
            if (result != MarketingWriteResult.Ok) return MarketingApi.Map(result, "tag");
            await MarketingApi.AuditAsync(audit, http, "marketing.tag.created", id.ToString(), new { name }, ct);
            return Results.Ok(new { id });
        }).WithName("CreateMarketingTag");

        group.MapPut("/tags/{id:guid}", async (Guid id, [FromBody] MarketingNameRequest req, HttpContext http,
            IMarketingAudienceRepository repo, IAuditLogger audit, CancellationToken ct) =>
        {
            if (TagName(req.Name, out var name) is { } error) return MarketingApi.BadRequest(error);
            var result = await repo.RenameTagAsync(id, name, ct);
            if (result == MarketingWriteResult.Ok)
                await MarketingApi.AuditAsync(audit, http, "marketing.tag.renamed", id.ToString(), new { name }, ct);
            return MarketingApi.Map(result, "tag");
        }).WithName("RenameMarketingTag");

        group.MapDelete("/tags/{id:guid}", async (Guid id, HttpContext http,
            IMarketingAudienceRepository repo, IAuditLogger audit, CancellationToken ct) =>
        {
            var result = await repo.DeleteTagAsync(id, ct);
            if (result == MarketingWriteResult.Ok)
                await MarketingApi.AuditAsync(audit, http, "marketing.tag.deleted", id.ToString(), null, ct);
            return MarketingApi.Map(result, "tag", "A segment or sign-up form still uses this tag. Change that first.");
        }).WithName("DeleteMarketingTag");
    }

    /// The separators of an imported tag column can't be part of a name.
    private static string? TagName(string? input, out string name)
        => MarketingApi.Text(input, "Name", MarketingApi.MaxNameLength, required: true, out name)
           ?? (name.IndexOfAny([',', ';', '|', '"']) >= 0 ? "A tag name can't contain , ; | or \"." : null);

    private static void MapSegments(RouteGroupBuilder group)
    {
        group.MapGet("/segments", async (IMarketingAudienceRepository repo, CancellationToken ct) =>
            Results.Ok(new { items = await repo.ListSegmentsAsync(ct) })).WithName("ListMarketingSegments");
        group.MapPost("/segments", (MarketingSegmentRequest req, HttpContext http, IMarketingAudienceRepository repo,
            IAuditLogger audit, CancellationToken ct) => SaveSegment(null, req, http, repo, audit, ct)).WithName("CreateMarketingSegment");
        group.MapPut("/segments/{id:guid}", (Guid id, MarketingSegmentRequest req, HttpContext http, IMarketingAudienceRepository repo,
            IAuditLogger audit, CancellationToken ct) => SaveSegment(id, req, http, repo, audit, ct)).WithName("UpdateMarketingSegment");

        group.MapDelete("/segments/{id:guid}", async (Guid id, HttpContext http,
            IMarketingAudienceRepository repo, IAuditLogger audit, CancellationToken ct) =>
        {
            var result = await repo.DeleteSegmentAsync(id, ct);
            if (result == MarketingWriteResult.Ok)
                await MarketingApi.AuditAsync(audit, http, "marketing.segment.deleted", id.ToString(), null, ct);
            return MarketingApi.Map(result, "segment");
        }).WithName("DeleteMarketingSegment");

        // How many addresses the rules reach per category; empty = everyone.
        group.MapPost("/segments/reach", async ([FromBody] MarketingSegmentRequest req,
            IMarketingAudienceRepository repo, CancellationToken ct) =>
            Rules(req, out var rules) is { } error
                ? MarketingApi.BadRequest(error)
                : Results.Ok(await repo.GetReachAsync(rules, ct))).WithName("GetMarketingReach");
    }

    private static string? Rules(MarketingSegmentRequest req, out MarketingTagRules rules)
    {
        rules = new MarketingTagRules(
            (req.AnyTagIds ?? []).Distinct().ToArray(), (req.AllTagIds ?? []).Distinct().ToArray(), (req.NoneTagIds ?? []).Distinct().ToArray());
        if (MarketingApi.TagIds(rules.Any, rules.All, rules.None) is { } error) return error;
        var all = rules.Any.Concat(rules.All).Concat(rules.None).ToList();
        return all.Distinct().Count() == all.Count ? null : "Use each tag in one rule only.";
    }

    private static async Task<IResult> SaveSegment(Guid? id, MarketingSegmentRequest req, HttpContext http,
        IMarketingAudienceRepository repo, IAuditLogger audit, CancellationToken ct)
    {
        var error = MarketingApi.Text(req.Name, "Name", MarketingApi.MaxNameLength, required: true, out var name)
            ?? MarketingApi.Text(req.Description, "Description", MarketingApi.MaxDescriptionLength, required: false, out _)
            ?? Rules(req, out _);
        if (error is not null) return MarketingApi.BadRequest(error);
        Rules(req, out var rules);
        if (rules.IsEmpty) return MarketingApi.BadRequest("Choose at least one tag.");

        var (result, saved) = await repo.SaveSegmentAsync(id, name, (req.Description ?? "").Trim(), rules, ct);
        if (result == MarketingWriteResult.NotFound)
            return Results.Conflict(new { error = "The segment or one of its tags was deleted meanwhile. Refresh the page.", code = "stale" });
        if (result != MarketingWriteResult.Ok) return MarketingApi.Map(result, "segment");
        await MarketingApi.AuditAsync(audit, http, id is null ? "marketing.segment.created" : "marketing.segment.updated",
            saved.ToString(), new { name, rules.Any, rules.All, rules.None }, ct);
        return Results.Ok(new { id = saved });
    }

    private static void MapCategories(RouteGroupBuilder group)
    {
        group.MapGet("/categories", async (IMarketingAudienceRepository repo, CancellationToken ct) =>
            Results.Ok(new { items = await repo.ListCategoriesAsync(ct) })).WithName("ListMarketingCategories");

        group.MapPost("/categories", async ([FromBody] MarketingCategoryRequest req, HttpContext http,
            IMarketingAudienceRepository repo, IAuditLogger audit, CancellationToken ct) =>
        {
            if (CategoryText(req, out var name, out var description) is { } error) return MarketingApi.BadRequest(error);
            if (req.Kind is not (MarketingCategoryKinds.Marketing or MarketingCategoryKinds.Service))
                return MarketingApi.BadRequest("Choose Marketing or Service.");
            if (req.Kind == MarketingCategoryKinds.Service && !IsAdmin(http))
                return AdminOnly("Only an administrator can add a service category: recipients can't unsubscribe from it.");
            var (result, id) = await repo.CreateCategoryAsync(name, description, req.Kind, ct);
            if (result != MarketingWriteResult.Ok) return MarketingApi.Map(result, "category");
            await MarketingApi.AuditAsync(audit, http, "marketing.category.created", id.ToString(), new { name, req.Kind }, ct);
            return Results.Ok(new { id });
        }).WithName("CreateMarketingCategory");

        group.MapPut("/categories/{id:guid}", async (Guid id, [FromBody] MarketingCategoryRequest req, HttpContext http,
            IMarketingAudienceRepository repo, IAuditLogger audit, CancellationToken ct) =>
        {
            if (CategoryText(req, out var name, out var description) is { } error) return MarketingApi.BadRequest(error);
            var existing = (await repo.ListCategoriesAsync(ct)).FirstOrDefault(c => c.Id == id);
            if (existing is null) return Results.NotFound();
            // A mailing category is what people unsubscribed from, so it can
            // never turn into one they can't unsubscribe from.
            if (req.Kind is not null && req.Kind != existing.Kind)
                return Results.Conflict(new { error = "The type of a category can't change. Add a new category instead.", code = "kind_fixed" });
            if (existing.Kind == MarketingCategoryKinds.Service && !IsAdmin(http))
                return AdminOnly("Only an administrator can change a service category.");
            var result = await repo.UpdateCategoryAsync(id, name, description, req.IsActive ?? existing.IsActive, ct);
            if (result == MarketingWriteResult.Ok)
                await MarketingApi.AuditAsync(audit, http, "marketing.category.updated", id.ToString(),
                    new { name, isActive = req.IsActive ?? existing.IsActive }, ct);
            return MarketingApi.Map(result, "category");
        }).WithName("UpdateMarketingCategory");
    }

    private static string? CategoryText(MarketingCategoryRequest req, out string name, out string description)
    {
        description = string.Empty;
        return MarketingApi.Text(req.Name, "Name", MarketingApi.MaxNameLength, required: true, out name)
            ?? MarketingApi.Text(req.Description, "Description", MarketingApi.MaxDescriptionLength, required: false, out description);
    }

    private static void MapExclusions(RouteGroupBuilder group)
    {
        group.MapGet("/exclusions", async ([FromQuery] string? q, [FromQuery] int? page,
            IMarketingOptOutRepository repo, CancellationToken ct) =>
        {
            if (q is { Length: > 200 }) return MarketingApi.BadRequest("The search text is too long.");
            const int size = 50;
            var current = Math.Clamp(page ?? 1, 1, 100_000);
            var (items, total) = await repo.ListAsync(q, current, size, ct);
            return Results.Ok(new { items, total, page = current, pageSize = size });
        }).WithName("ListMarketingExclusions");

        // Someone unsubscribed by phone or mail.
        group.MapPost("/exclusions/opt-out", async ([FromBody] MarketingOptOutRequest req, HttpContext http,
            IMarketingOptOutRepository repo, IMarketingAudienceRepository audience, IAuditLogger audit, CancellationToken ct) =>
        {
            if (MarketingEmail.Normalize(req.Email) is not { } email) return MarketingApi.BadRequest("Enter a valid e-mail address.");
            if (req.CategoryId is { } cid
                && (await audience.ListCategoriesAsync(ct)).All(c => c.Id != cid || c.Kind != MarketingCategoryKinds.Marketing))
                return MarketingApi.BadRequest("Choose a marketing category.");
            if (await repo.AddOptOutAsync(email, req.CategoryId, MarketingOptOutSources.Agent, ActorContext.GetUserId(http), ct))
                await MarketingApi.AuditAsync(audit, http, "marketing.opt_out.added", email, new { req.CategoryId }, ct);
            return Results.NoContent();
        }).WithName("AddMarketingOptOut");

        group.MapPost("/exclusions/clear-opt-outs", async ([FromBody] MarketingEmailRequest req, HttpContext http,
            IMarketingOptOutRepository repo, IAuditLogger audit, CancellationToken ct) =>
        {
            if (!IsAdmin(http)) return AdminOnly("Only an administrator can undo an unsubscribe.");
            if (MarketingEmail.Normalize(req.Email) is not { } email) return MarketingApi.BadRequest("Enter a valid e-mail address.");
            var removed = await repo.ClearOptOutsAsync(email, ct);
            if (removed == 0) return Results.NotFound();
            await MarketingApi.AuditAsync(audit, http, "marketing.opt_out.cleared", email, new { removed }, ct);
            return Results.NoContent();
        }).WithName("ClearMarketingOptOuts");

        group.MapPost("/exclusions/block", async ([FromBody] MarketingBlockRequest req, HttpContext http,
            IMarketingOptOutRepository repo, IAuditLogger audit, CancellationToken ct) =>
        {
            if (MarketingEmail.Normalize(req.Email) is not { } email) return MarketingApi.BadRequest("Enter a valid e-mail address.");
            if (MarketingApi.Text(req.Note, "Note", MarketingApi.MaxDescriptionLength, required: false, out var note) is { } error)
                return MarketingApi.BadRequest(error);
            if (await repo.BlockAsync(email, note, ActorContext.GetUserId(http), ct))
                await MarketingApi.AuditAsync(audit, http, "marketing.address.blocked", email, null, ct);
            return Results.NoContent();
        }).WithName("BlockMarketingAddress");

        group.MapPost("/exclusions/unblock", async ([FromBody] MarketingEmailRequest req, HttpContext http,
            IMarketingOptOutRepository repo, IAuditLogger audit, CancellationToken ct) =>
        {
            if (!IsAdmin(http)) return AdminOnly("Only an administrator can unblock an address.");
            if (MarketingEmail.Normalize(req.Email) is not { } email) return MarketingApi.BadRequest("Enter a valid e-mail address.");
            if (!await repo.UnblockAsync(email, ct)) return Results.NotFound();
            await MarketingApi.AuditAsync(audit, http, "marketing.address.unblocked", email, null, ct);
            return Results.NoContent();
        }).WithName("UnblockMarketingAddress");
    }
}
