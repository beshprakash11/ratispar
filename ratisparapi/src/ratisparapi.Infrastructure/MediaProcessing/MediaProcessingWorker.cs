using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Options;
using ratisparapi.Core.Enums;
using ratisparapi.Infrastructure.Persistence;

namespace ratisparapi.Infrastructure.MediaProcessing;

/// <summary>
/// Picks up uploaded media from the database (the queue is persistent, so restarts lose nothing), claims each item with a
/// conditional update (safe across instances), and processes up to FFmpeg:MaxConcurrentJobs items in parallel.
/// Transient failures are retried with quadratic back-off; items stuck in Processing for 30 minutes are reclaimed.
/// </summary>
public sealed class MediaProcessingWorker(IServiceScopeFactory scopes, IOptions<FfmpegOptions> options, TimeProvider clock, ILogger<MediaProcessingWorker> logger)
    : BackgroundService, IMediaProcessingSignal
{
    private readonly SemaphoreSlim _wake = new(0, int.MaxValue);

    public void Signal() => _wake.Release();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var parallel = Math.Max(1, options.Value.MaxConcurrentJobs);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var claimed = await ClaimAsync(parallel, stoppingToken);
                if (claimed.Count > 0)
                {
                    await Parallel.ForEachAsync(claimed, new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = stoppingToken },
                        async (id, ct) =>
                        {
                            await using var scope = scopes.CreateAsyncScope();
                            await scope.ServiceProvider.GetRequiredService<MediaProcessor>().ProcessAsync(id, ct);
                        });
                    continue;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Media worker loop failed"); }

            try { await _wake.WaitAsync(TimeSpan.FromSeconds(10), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task<List<Guid>> ClaimAsync(int count, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = clock.GetUtcNow().UtcDateTime;
        var stale = now.AddMinutes(-30);

        var candidates = await db.MediaFiles.AsNoTracking()
            .Where(m => (m.Status == MediaStatus.Uploaded && m.ProcessingAttempts == 0)
                        || (m.Status == MediaStatus.Uploaded && m.UpdatedAt < now.AddMinutes(-1))
                        || (m.Status == MediaStatus.Processing && m.UpdatedAt < stale))
            .OrderBy(m => m.CreatedAt)
            .Select(m => new { m.Id, m.Status, m.ProcessingAttempts, m.UpdatedAt })
            .Take(count * 3).ToListAsync(ct);

        var claimed = new List<Guid>();
        foreach (var c in candidates)
        {
            if (claimed.Count >= count) break;
            if (c.Status == MediaStatus.Uploaded && c.ProcessingAttempts > 0
                && c.UpdatedAt > now.AddMinutes(-Math.Pow(c.ProcessingAttempts, 2))) continue; // back-off
            var updated = await db.MediaFiles
                .Where(m => m.Id == c.Id && m.Status == c.Status && m.UpdatedAt == c.UpdatedAt)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, MediaStatus.Processing).SetProperty(m => m.UpdatedAt, now), ct);
            if (updated == 1) claimed.Add(c.Id);
        }
        return claimed;
    }
}
