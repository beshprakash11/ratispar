using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Options;

namespace ratisparapi.Infrastructure.MediaProcessing;

public sealed class StorageHealthCheck(IUploadTempStore temp, IOptions<FileStorageOptions> options) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var probe = temp.NewScratchPath(".health");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
        }
        catch (Exception)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy("Storage not writable"));
        }
        return Task.FromResult(temp.AvailableFreeSpace < options.Value.MinFreeDiskBytes
            ? HealthCheckResult.Degraded("Low disk space")
            : HealthCheckResult.Healthy());
    }
}

public sealed class FfmpegHealthCheck(FfmpegRunner ffmpeg, IMemoryCache cache) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var ok = await cache.GetOrCreateAsync("health:ffmpeg", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
            return await ffmpeg.IsAvailableAsync(cancellationToken);
        });
        return ok ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("FFmpeg/FFprobe not available");
    }
}
