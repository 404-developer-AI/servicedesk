using Microsoft.Extensions.DependencyInjection;

namespace Servicedesk.Infrastructure.Calendar;

/// v0.1.61 — Outlook calendar planning from forms (moved out of
/// DependencyInjection.cs; registrations unchanged).
internal static class CalendarServices
{
    public static IServiceCollection AddCalendarServices(this IServiceCollection services)
    {
        services.AddSingleton<IGraphCalendarClient, GraphCalendarClient>();
        services.AddSingleton<ICalendarSyncRepository, CalendarSyncRepository>();
        services.AddSingleton<CalendarSyncSignal>();
        services.AddScoped<ICalendarSyncService, CalendarSyncService>();
        // Calendar schedules: recurring weekly appointments, same sync engine.
        services.AddSingleton<Schedules.IScheduleTemplateRepository, Schedules.ScheduleTemplateRepository>();
        services.AddSingleton<Schedules.IScheduleWeekRepository, Schedules.ScheduleWeekRepository>();
        services.AddSingleton<Schedules.IScheduleEventRepository, Schedules.ScheduleEventRepository>();
        services.AddScoped<Schedules.IScheduleService, Schedules.ScheduleService>();
        services.AddScoped<Schedules.IScheduleSyncService, Schedules.ScheduleSyncService>();
        services.AddSingleton<Search.CalendarScheduleSearchSource>();
        services.AddSingleton<Domain.Search.ISearchSource>(sp => new Search.ScopedSearchSource(sp.GetRequiredService<Search.CalendarScheduleSearchSource>()));
        services.AddHostedService<CalendarSyncWorker>();
        return services;
    }
}
