using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Servicedesk.Api.Auth;
using Servicedesk.Infrastructure.Audit;
using Servicedesk.Infrastructure.Marketing;
using Servicedesk.Infrastructure.Settings;

namespace Servicedesk.Api.Marketing;

public sealed record MarketingImportRequest(
    string? Target, MarketingImportMapping? Mapping, string? ConsentBasis, string? ConsentNote,
    Guid[]? TagIds, bool OverwriteExisting, bool DryRun);

/// CSV import in two calls with the same file: inspect (columns, sample and a
/// guessed mapping) and run (as a dry run first, then for real). The file is
/// never stored.
internal static class MarketingImportEndpoints
{
    private const int SampleRows = 5;
    private const long MultipartOverheadBytes = 256 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static RouteGroupBuilder MapMarketingImportEndpoints(this RouteGroupBuilder group)
    {
        group.MapPost("/import/inspect", async (HttpContext http, ISettingsService settings, CancellationToken ct) =>
        {
            var (error, file, _) = await ReadAsync(http, settings, ct);
            if (file is null) return error!;
            return Results.Ok(new
            {
                headers = file.Headers,
                sample = file.Rows.Take(SampleRows).Select(r => r.Cells),
                rows = file.Rows.Count,
                mapping = MarketingImportMapping.Guess(file.Headers),
            });
        }).WithName("InspectMarketingImport");

        group.MapPost("/import", async (HttpContext http, ISettingsService settings, IMarketingImportService import,
            IAuditLogger audit, CancellationToken ct) =>
        {
            var (error, file, form) = await ReadAsync(http, settings, ct);
            if (file is null) return error!;

            MarketingImportRequest? req;
            try { req = JsonSerializer.Deserialize<MarketingImportRequest>(form!["options"].ToString(), Json); }
            catch (JsonException) { req = null; }
            if (req?.Mapping is not { } map) return MarketingApi.BadRequest("The import options are missing.");

            var columns = new int?[] { map.Email, map.FirstName, map.LastName, map.CompanyName, map.Tags };
            if (columns.Any(c => c is { } i && (i < 0 || i >= file.Headers.Count)))
                return MarketingApi.BadRequest("Choose the column that holds the e-mail address.");

            var optOuts = req.Target == MarketingImportTargets.OptOuts;
            if (!optOuts && req.Target != MarketingImportTargets.Addresses) return MarketingApi.BadRequest("Choose what to import.");
            var note = string.Empty;
            if (!optOuts && MarketingApi.Consent(req.ConsentBasis, req.ConsentNote, out note) is { } consentError)
                return MarketingApi.BadRequest(consentError);
            if (MarketingApi.TagIds(req.TagIds) is { } tagError) return MarketingApi.BadRequest(tagError);

            var report = await import.RunAsync(file, new MarketingImportOptions(
                req.Target!, map, req.ConsentBasis ?? "", note, req.TagIds ?? [], req.OverwriteExisting),
                ActorContext.GetUserId(http), req.DryRun, ct);

            if (!req.DryRun)
                await MarketingApi.AuditAsync(audit, http, "marketing.import.completed", null, new
                {
                    req.Target, req.ConsentBasis, consentNote = note, report.Rows, report.Added, report.Existing, report.Invalid, report.Duplicates,
                }, ct);
            return Results.Ok(report);
        }).WithName("RunMarketingImport");
        return group;
    }

    private static async Task<(IResult? Error, MarketingCsvFile? File, IFormCollection? Form)> ReadAsync(
        HttpContext http, ISettingsService settings, CancellationToken ct)
    {
        if (!http.Request.HasFormContentType) return (MarketingApi.BadRequest("multipart/form-data required."), null, null);

        var maxMb = Math.Clamp(await settings.GetOrAsync<int>(SettingKeys.Marketing.ImportMaxFileMb, 5, ct), 1, 20);
        var maxBytes = maxMb * 1024L * 1024L;
        var sizeFeature = http.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (sizeFeature is { IsReadOnly: false }) sizeFeature.MaxRequestBodySize = maxBytes + MultipartOverheadBytes;
        var tooLarge = Results.Json(new { error = $"The file is larger than {maxMb} MB." }, statusCode: StatusCodes.Status413PayloadTooLarge);
        if (http.Request.ContentLength > maxBytes + MultipartOverheadBytes) return (tooLarge, null, null);

        IFormCollection form;
        try { form = await http.Request.ReadFormAsync(ct); }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge) { return (tooLarge, null, null); }
        catch (InvalidDataException) { return (tooLarge, null, null); }

        var upload = form.Files.GetFile("file");
        if (upload is null || upload.Length == 0) return (MarketingApi.BadRequest("Choose a CSV file."), null, null);
        if (upload.Length > maxBytes) return (tooLarge, null, null);

        using var buffer = new MemoryStream((int)upload.Length);
        await upload.CopyToAsync(buffer, ct);
        var maxRows = Math.Clamp(await settings.GetOrAsync<int>(SettingKeys.Marketing.ImportMaxRows, 5000, ct), 1, 50_000);
        var file = MarketingCsv.Parse(buffer.ToArray(), maxRows);
        return file.Error is { } error ? (MarketingApi.BadRequest(error), null, null) : (null, file, form);
    }
}
