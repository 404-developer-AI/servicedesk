using Microsoft.Extensions.DependencyInjection;
using Servicedesk.Infrastructure.Insights.CustomerHours;
using Servicedesk.Infrastructure.Insights.Rewind;

namespace Servicedesk.Infrastructure.Insights;

/// The Insights reporting services, registered as one area.
public static class InsightsServiceRegistration
{
    public static IServiceCollection AddInsights(this IServiceCollection services)
    {
        services.AddSingleton<IInsightsService, InsightsService>();
        services.AddSingleton<IAgentInsightsService, AgentInsightsService>();
        // v0.1.31 — Rewind: quarter-hour snapshots of tracked views.
        services.AddSingleton<IRewindStore, RewindStore>();
        services.AddSingleton<IRewindLayoutService, RewindLayoutService>();
        services.AddSingleton<IRewindCaptureService, RewindCaptureService>();
        services.AddSingleton<IRewindService, RewindService>();
        services.AddHostedService<RewindWorker>();
        // v0.1.70 — Customer hours: logged ticket time per company.
        services.AddSingleton<ICustomerHoursService, CustomerHoursService>();
        return services;
    }
}
