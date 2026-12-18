using Microsoft.Extensions.DependencyInjection;

namespace Servicedesk.Infrastructure.Integrations.Claude;

/// Claude AI registration. One install-wide Anthropic API key
/// (protected_secrets); every feature shares the key, the zero-data-retention
/// gate, the per-agent monthly euro budget, the pricing and the usage log.
/// Request-driven, no background worker.
internal static class ClaudeServices
{
    public static IServiceCollection AddClaudeServices(this IServiceCollection services)
    {
        services.AddSingleton<IClaudeApiClient, ClaudeApiClient>();
        services.AddHttpClient(ClaudeApiClient.HttpClientName);
        services.AddSingleton<IClaudeUsageStore, ClaudeUsageStore>();
        // Single, tool-free calls: the ticket features (strictly scoped to the
        // one ticket) and the marketing mail designer.
        services.AddSingleton<IClaudeCallRunner, ClaudeCallRunner>();
        services.AddSingleton<IClaudeAssistService, ClaudeAssistService>();
        // KB chat: a single auth-scoped KB search tool, no internet.
        services.AddSingleton<IKbChatService, KbChatService>();
        return services;
    }
}
