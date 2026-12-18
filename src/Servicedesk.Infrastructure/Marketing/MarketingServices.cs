using Microsoft.Extensions.DependencyInjection;
using Servicedesk.Domain.Search;
using Servicedesk.Infrastructure.Mail.Graph;
using Servicedesk.Infrastructure.Search;
using Servicedesk.Infrastructure.Security;

namespace Servicedesk.Infrastructure.Marketing;

/// Marketing registration (ARCHITECTURE.md → Marketing).
internal static class MarketingServices
{
    public static IServiceCollection AddMarketingServices(this IServiceCollection services)
    {
        services.AddSingleton<IMarketingSubscriberRepository, MarketingSubscriberRepository>();
        services.AddSingleton<IMarketingAudienceRepository, MarketingAudienceRepository>();
        services.AddSingleton<IMarketingOptOutRepository, MarketingOptOutRepository>();
        services.AddSingleton<IMarketingImportService, MarketingImportService>();
        services.AddSingleton<IMarketingTemplateRepository, MarketingTemplateRepository>();
        services.AddSingleton<IMarketingComposer, MarketingComposer>();
        services.AddSingleton<IMarketingAiService, MarketingAiService>();
        services.AddSingleton<IMarketingAiDesigner, MarketingAiDesigner>();
        services.AddSingleton<IMarketingPageReader, MarketingPageReader>();
        services.AddHttpClient(MarketingPageReader.HttpClientName).ConfigurePrimaryHttpMessageHandler(PublicHttp.CreateHandler);
        services.AddSingleton<IMarketingMailingRepository, MarketingMailingRepository>();
        services.AddSingleton<IMarketingOutboxRepository, MarketingOutboxRepository>();
        services.AddSingleton<IMarketingInboxRepository, MarketingInboxRepository>();
        services.AddSingleton<IMarketingTestRepository, MarketingTestRepository>();
        services.AddSingleton<IMarketingFormRepository, MarketingFormRepository>();
        services.AddSingleton<IMarketingSignupRepository, MarketingSignupRepository>();
        services.AddScoped<IMarketingSignupSender, MarketingSignupSender>();
        services.AddScoped<IMarketingSendService, MarketingSendService>();
        services.AddScoped<IMarketingInboxService, MarketingInboxService>();
        services.AddSingleton<IMarketingTrackingRepository, MarketingTrackingRepository>();
        services.AddScoped<IMarketingLinkService, MarketingLinkService>();
        services.AddSingleton<MarketingSendSignal>();
        services.AddHostedService<MarketingSendWorker>();
        services.AddHostedService<MarketingInboxWorker>();
        // The one Graph mail client, so MIME mail shares its token and
        // immutable-id pipeline.
        services.AddSingleton<IGraphMimeSender>(sp => (IGraphMimeSender)sp.GetRequiredService<IGraphMailClient>());

        services.AddSingleton<MarketingSubscriberSearchSource>();
        services.AddSingleton<ISearchSource>(sp => new ScopedSearchSource(sp.GetRequiredService<MarketingSubscriberSearchSource>()));
        services.AddSingleton<MarketingTemplateSearchSource>();
        services.AddSingleton<ISearchSource>(sp => new ScopedSearchSource(sp.GetRequiredService<MarketingTemplateSearchSource>()));
        services.AddSingleton<MarketingMailingSearchSource>();
        services.AddSingleton<ISearchSource>(sp => new ScopedSearchSource(sp.GetRequiredService<MarketingMailingSearchSource>()));
        services.AddSingleton<MarketingFormSearchSource>();
        services.AddSingleton<ISearchSource>(sp => new ScopedSearchSource(sp.GetRequiredService<MarketingFormSearchSource>()));
        return services;
    }
}
