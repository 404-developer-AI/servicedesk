using System.Text.Json.Nodes;
using Servicedesk.Infrastructure.Secrets;
using Servicedesk.Infrastructure.Settings;

namespace Servicedesk.Infrastructure.Integrations.Claude;

/// Runs one single-shot AI call for any feature: the switches, the key, the
/// zero-data-retention confirmation and the per-agent budget are checked here,
/// and usage and cost are logged here. Features only build their prompt.
public interface IClaudeCallRunner
{
    /// <paramref name="outputSchema"/> makes the answer JSON of that shape
    /// (the result then has no HTML). <paramref name="minTokens"/> gives a long
    /// answer room beyond the shared limit.
    Task<ClaudeProposalResult> RunAsync(
        string feature,
        Guid? ticketId,
        Guid userId,
        Func<Task<(string SystemPrompt, string UserText, IReadOnlyList<ClaudeImageInput> Images)>> buildPrompt,
        CancellationToken ct,
        JsonObject? outputSchema = null,
        int? minTokens = null);
}

/// <inheritdoc cref="IClaudeCallRunner"/>
public sealed class ClaudeCallRunner : IClaudeCallRunner
{
    private readonly ISettingsService _settings;
    private readonly IProtectedSecretStore _secrets;
    private readonly IClaudeApiClient _api;
    private readonly IClaudeUsageStore _usage;

    public ClaudeCallRunner(ISettingsService settings, IProtectedSecretStore secrets, IClaudeApiClient api, IClaudeUsageStore usage)
    {
        _settings = settings;
        _secrets = secrets;
        _api = api;
        _usage = usage;
    }

    /// Shared pipeline for every single-shot assist call: guards (kill-switch,
    /// key, ZDR, budget — no API call, no cost), prompt assembly via
    /// <paramref name="buildPrompt"/>, the API call, and usage logging tagged
    /// with <paramref name="feature"/>.
    public async Task<ClaudeProposalResult> RunAsync(
        string feature,
        Guid? ticketId,
        Guid userId,
        Func<Task<(string SystemPrompt, string UserText, IReadOnlyList<ClaudeImageInput> Images)>> buildPrompt,
        CancellationToken ct,
        JsonObject? outputSchema = null,
        int? minTokens = null)
    {
        var monthStartUtc = MonthStartUtc(DateTime.UtcNow);

        // ---- Guards (no API call, no cost) -----------------------------
        var enabled = await _settings.GetAsync<bool>(SettingKeys.Claude.Enabled, ct);
        if (!enabled)
            return await BlockedAsync(feature, userId, ticketId, "disabled", ClaudeProposalOutcome.Disabled,
                "The Claude AI assistant is turned off.", monthStartUtc, ct);

        var hasKey = await _secrets.HasAsync(ProtectedSecretKeys.ClaudeApiKey, ct);
        if (!hasKey)
            return await BlockedAsync(feature, userId, ticketId, "not_configured", ClaudeProposalOutcome.NotConfigured,
                "The Claude AI assistant has no API key configured.", monthStartUtc, ct);

        var zdrConfirmed = await _settings.GetAsync<bool>(SettingKeys.Claude.ZeroDataRetentionConfirmed, ct);
        if (!zdrConfirmed)
            return await BlockedAsync(feature, userId, ticketId, "zdr_not_confirmed", ClaudeProposalOutcome.ZdrNotConfirmed,
                "Zero data retention has not been confirmed for the Claude organisation.", monthStartUtc, ct);

        var effectiveBudgetCents = await ResolveBudgetCentsAsync(userId, ct);
        var budgetMicro = (long)effectiveBudgetCents * 10_000L;
        if (effectiveBudgetCents <= 0)
            return await BlockedAsync(feature, userId, ticketId, "no_budget", ClaudeProposalOutcome.NoBudget,
                "You have no Claude AI budget assigned.", monthStartUtc, ct);

        var spendMicro = await _usage.GetMonthSpendMicroEurAsync(userId, monthStartUtc, ct);
        if (spendMicro >= budgetMicro)
        {
            await _usage.LogAsync(new ClaudeUsageEntry(userId, ticketId, "", 0, 0, 0, 0, "blocked", "budget_exceeded", null, feature), ct);
            return new ClaudeProposalResult(ClaudeProposalOutcome.BudgetExceeded, null, null,
                "Your monthly Claude AI budget is exhausted.", 0, 0, 0, 0, spendMicro, budgetMicro);
        }

        // ---- Build the scoped prompt -----------------------------------
        var (systemPrompt, userText, images) = await buildPrompt();
        var auditEventType = feature switch
        {
            ClaudeFeatures.Summary => ClaudeEventTypes.SummaryCall,
            ClaudeFeatures.Status => ClaudeEventTypes.StatusCall,
            ClaudeFeatures.Marketing => ClaudeEventTypes.MarketingCall,
            _ => ClaudeEventTypes.ProposalCall,
        };
        // Summary and status fill a template; the proposal is free-form.
        var fillsTemplate = feature is ClaudeFeatures.Summary or ClaudeFeatures.Status;

        var (model, effort) = await ResolveModelAsync(feature, ct);

        // ---- Call + log -------------------------------------------------
        try
        {
            var result = await _api.CreateProposalAsync(systemPrompt, userText, images, auditEventType, model, effort, ct, outputSchema, minTokens);

            // Priced by the model that answered; the shared settings are the
            // fallback for a model missing from the price list.
            var price = ClaudeModelPrices.Resolve(
                await _settings.GetAsync<string>(SettingKeys.Claude.ModelPrices, ct), result.Model);
            var inputPriceCents = price?.InputCentsPerMTok ?? await _settings.GetAsync<int>(SettingKeys.Claude.InputPriceCentsPerMTok, ct);
            var outputPriceCents = price?.OutputCentsPerMTok ?? await _settings.GetAsync<int>(SettingKeys.Claude.OutputPriceCentsPerMTok, ct);
            var costMicro = ((long)result.InputTokens * inputPriceCents + (long)result.OutputTokens * outputPriceCents) / 100L;

            var refused = string.Equals(result.StopReason, "refusal", StringComparison.OrdinalIgnoreCase);

            await _usage.LogAsync(new ClaudeUsageEntry(
                userId, ticketId, result.Model, result.InputTokens, result.OutputTokens,
                costMicro, images.Count, "ok", refused ? "refusal" : null, result.RequestId, feature), ct);

            var newSpend = spendMicro + costMicro;

            if (refused || string.IsNullOrWhiteSpace(result.Text))
            {
                return new ClaudeProposalResult(
                    ClaudeProposalOutcome.Refused, null, null,
                    feature switch
                    {
                        ClaudeFeatures.Summary => "The assistant declined to produce a summary for this ticket's content.",
                        ClaudeFeatures.Status => "The assistant declined to produce a status update for this ticket's content.",
                        ClaudeFeatures.Marketing => "The assistant declined to write this text.",
                        _ => "The assistant declined to produce a proposal for this ticket's content.",
                    },
                    result.InputTokens, result.OutputTokens, costMicro, images.Count, newSpend, budgetMicro);
            }

            var text = fillsTemplate ? StripCodeFence(result.Text) : result.Text;
            return new ClaudeProposalResult(
                ClaudeProposalOutcome.Ok,
                text,
                outputSchema is null ? ClaudeMarkdown.MarkdownToHtml(text) : null,
                null,
                result.InputTokens, result.OutputTokens, costMicro, images.Count, newSpend, budgetMicro);
        }
        catch (ClaudeApiException ex)
        {
            // The client already wrote an integration_audit row; record the
            // failed attempt in the usage log too (zero cost — a failed call
            // is not billed) so it is visible in the per-agent overview.
            await _usage.LogAsync(new ClaudeUsageEntry(
                userId, ticketId, "", 0, 0, 0, images.Count, "error",
                ex.UpstreamErrorCode ?? "api_error", null, feature), ct);
            throw;
        }
    }

    /// Model + effort per feature: the summary and the status update have
    /// their own (speed over depth); empty falls back to the proposal's.
    private async Task<(string Model, string Effort)> ResolveModelAsync(string feature, CancellationToken ct)
    {
        var baseModel = (await _settings.GetAsync<string>(SettingKeys.Claude.Model, ct) ?? string.Empty).Trim();
        if (baseModel.Length == 0) baseModel = "claude-sonnet-5-5";
        var baseEffort = (await _settings.GetAsync<string>(SettingKeys.Claude.Effort, ct) ?? "off").Trim();

        var (modelKey, effortKey) = feature switch
        {
            ClaudeFeatures.Summary => (SettingKeys.Claude.SummaryModel, SettingKeys.Claude.SummaryEffort),
            ClaudeFeatures.Status => (SettingKeys.Claude.StatusModel, SettingKeys.Claude.StatusEffort),
            ClaudeFeatures.Marketing => (SettingKeys.Marketing.AiModel, SettingKeys.Marketing.AiEffort),
            _ => (null, null),
        };
        if (modelKey is null || effortKey is null) return (baseModel, baseEffort);

        var model = (await _settings.GetAsync<string>(modelKey, ct) ?? string.Empty).Trim();
        var effort = (await _settings.GetAsync<string>(effortKey, ct) ?? string.Empty).Trim();
        return (model.Length > 0 ? model : baseModel, effort.Length > 0 ? effort : baseEffort);
    }

    /// Defensive: if the model wraps the filled template in a ``` fence
    /// despite the instructions, unwrap it so the template's own formatting
    /// renders instead of a code block.
    internal static string StripCodeFence(string text)
    {
        var t = text.Trim();
        if (t.Length < 6 || !t.StartsWith("```", StringComparison.Ordinal) || !t.EndsWith("```", StringComparison.Ordinal))
            return t;
        var firstNewline = t.IndexOf('\n');
        if (firstNewline < 0 || firstNewline > t.Length - 4) return t;
        return t[(firstNewline + 1)..^3].Trim();
    }

    // ---- Budget --------------------------------------------------------

    private async Task<int> ResolveBudgetCentsAsync(Guid userId, CancellationToken ct)
    {
        var overrideCents = await _usage.GetUserBudgetOverrideCentsAsync(userId, ct);
        if (overrideCents.HasValue) return overrideCents.Value;
        return await _settings.GetAsync<int>(SettingKeys.Claude.DefaultMonthlyBudgetEurCents, ct);
    }

    private static DateTime MonthStartUtc(DateTime nowUtc) =>
        new(nowUtc.Year, nowUtc.Month, 1, 0, 0, 0, DateTimeKind.Utc);

    private async Task<ClaudeProposalResult> BlockedAsync(
        string feature, Guid userId, Guid? ticketId, string code, ClaudeProposalOutcome outcome,
        string message, DateTime monthStartUtc, CancellationToken ct)
    {
        await _usage.LogAsync(new ClaudeUsageEntry(userId, ticketId, "", 0, 0, 0, 0, "blocked", code, null, feature), ct);
        var spend = await _usage.GetMonthSpendMicroEurAsync(userId, monthStartUtc, ct);
        return new ClaudeProposalResult(outcome, null, null, message, 0, 0, 0, 0, spend, 0);
    }
}
