using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Options;

namespace ratisparapi.Infrastructure.MediaProcessing;

/// <summary>Runs media housekeeping every 15 minutes (expired uploads, temp files, unsent chat files, retention purge, disk check).</summary>
public sealed class MediaMaintenanceService(IServiceScopeFactory scopes, IOptions<FileStorageOptions> storage, ILogger<MediaMaintenanceService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var cleanup = scope.ServiceProvider.GetRequiredService<MediaCleanupService>();
                var expired = await cleanup.CleanupExpiredUploadsAsync(stoppingToken);
                var tempFiles = await cleanup.CleanupTemporaryFilesAsync(stoppingToken);
                var unsent = await cleanup.CleanupUnattachedChatMediaAsync(stoppingToken);
                var purged = await cleanup.PurgeDeletedMediaAsync(stoppingToken);
                await cleanup.CheckStorageAsync(storage.Value.MinFreeDiskBytes);
                if (expired + tempFiles + unsent + purged > 0)
                    logger.LogInformation("Media cleanup: {Expired} expired uploads, {Temp} temp files, {Unsent} unsent chat files, {Purged} purged",
                        expired, tempFiles, unsent, purged);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Media maintenance failed"); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
