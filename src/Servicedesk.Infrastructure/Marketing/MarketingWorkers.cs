using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Servicedesk.Infrastructure.Performance;
using Servicedesk.Infrastructure.Settings;
using Servicedesk.Infrastructure.Storage;

namespace Servicedesk.Infrastructure.Marketing;

/// Wakes the send worker right after a mailing is confirmed or resumed.
public sealed class MarketingSendSignal
{
    private readonly SemaphoreSlim _signal = new(0, 1);

    public void Wake()
    {
        try { _signal.Release(); } catch (SemaphoreFullException) { }
    }

    public Task<bool> WaitAsync(TimeSpan timeout, CancellationToken ct) => _signal.WaitAsync(timeout, ct);
}

/// Sends due mailings, one mail at a time at the pace the sender returns.
public sealed class MarketingSendWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly MarketingSendSignal _signal;
    private readonly ILogger<MarketingSendWorker> _logger;

    public MarketingSendWorker(IServiceScopeFactory scopes, MarketingSendSignal signal, ILogger<MarketingSendWorker> logger)
    {
        _scopes = scopes;
        _signal = signal;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            var lastHousekeeping = DateTime.MinValue;
            while (!stoppingToken.IsCancellationRequested)
            {
                TimeSpan? next = null;
                using (var run = PerfWorkerRun.Start("marketing-send"))
                {
                    try
                    {
                        await using var scope = _scopes.CreateAsyncScope();
                        var sender = scope.ServiceProvider.GetRequiredService<IMarketingSendService>();
                        next = await sender.SendNextAsync(stoppingToken);
                        // Also as soon as the last mail is out, so a mailing is reported done promptly.
                        if (next is null || DateTime.UtcNow - lastHousekeeping > TimeSpan.FromMinutes(1))
                        {
                            await sender.HousekeepAsync(stoppingToken);
                            lastHousekeeping = DateTime.UtcNow;
                        }
                    }
                    catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                    {
                        next = null;
                        run.Fail(ex);
                        _logger.LogWarning(ex, "MarketingSendWorker iteration failed.");
                    }
                }
                if (next is { } pause) await Task.Delay(pause, stoppingToken);
                else await _signal.WaitAsync(TimeSpan.FromMinutes(1), stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}

/// Reads the marketing mailbox on the same interval as the queue mailboxes.
public sealed class MarketingInboxWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<MarketingInboxWorker> _logger;

    public MarketingInboxWorker(IServiceScopeFactory scopes, ILogger<MarketingInboxWorker> logger)
    {
        _scopes = scopes;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(40), stoppingToken);
            var failures = 0;
            while (!stoppingToken.IsCancellationRequested)
            {
                var seconds = 60;
                using (var run = PerfWorkerRun.Start("marketing-inbox"))
                {
                    try
                    {
                        await using var scope = _scopes.CreateAsyncScope();
                        seconds = Math.Max(10, await scope.ServiceProvider.GetRequiredService<ISettingsService>()
                            .GetAsync<int>(SettingKeys.Mail.PollingIntervalSeconds, stoppingToken));
                        // A full disk stops every mail intake; the mail waits in the mailbox.
                        if (scope.ServiceProvider.GetService<IBlobDiskStatus>() is not { IsCritical: true })
                            await scope.ServiceProvider.GetRequiredService<IMarketingInboxService>().PollAsync(stoppingToken);
                        failures = 0;
                    }
                    catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                    {
                        failures++;
                        run.Fail(ex);
                        _logger.LogDebug(ex, "MarketingInboxWorker iteration failed.");
                    }
                }
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(1800, seconds * Math.Pow(2, Math.Min(failures, 10)))), stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
