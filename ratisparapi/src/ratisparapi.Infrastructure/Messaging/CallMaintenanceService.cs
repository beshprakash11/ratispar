using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ratisparapi.Application.Features.Chat;

namespace ratisparapi.Infrastructure.Messaging;

/// <summary>Every 10 seconds: unanswered calls become missed; calls over the maximum duration are ended.</summary>
public sealed class CallMaintenanceService(IServiceScopeFactory scopes, ILogger<CallMaintenanceService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ICallService>().ExpireAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Call expiry failed"); }
        }
    }
}
