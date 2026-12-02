using ratisparapi.Application.Abstractions;

namespace ratisparapi.Infrastructure.Storage;

/// <summary>Default provider: files on the server's disk under FileStorage:RootPath (outside the web root).</summary>
public sealed class LocalFileStorageService(StoragePaths paths) : IStorageService
{
    public string ProviderName => "Local";

    public async Task SaveFileAsync(string key, string localPath, string contentType, CancellationToken ct = default)
    {
        var target = StoragePaths.Resolve(paths.Root, key);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var tmp = target + ".tmp";
        await using (var src = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
        await using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
            await src.CopyToAsync(dst, ct);
        File.Move(tmp, target, overwrite: true);
    }

    public Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default)
    {
        var path = StoragePaths.Resolve(paths.Root, key);
        return Task.FromResult<Stream?>(File.Exists(path)
            ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous)
            : null);
    }

    public string? TryGetLocalPath(string key)
    {
        var path = StoragePaths.Resolve(paths.Root, key);
        return File.Exists(path) ? path : null;
    }

    public Task<string?> GetPresignedUrlAsync(string key, TimeSpan lifetime, CancellationToken ct = default) => Task.FromResult<string?>(null);

    public async Task<string> DownloadToTempAsync(string key, CancellationToken ct = default)
    {
        var source = StoragePaths.Resolve(paths.Root, key);
        var dest = Path.Combine(paths.TemporaryRoot, "scratch", $"{Guid.NewGuid():N}{Path.GetExtension(source)}");
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        await using var src = File.OpenRead(source);
        await using var dst = File.Create(dest);
        await src.CopyToAsync(dst, ct);
        return dest;
    }

    public Task<bool> ExistsAsync(string key, CancellationToken ct = default) => Task.FromResult(File.Exists(StoragePaths.Resolve(paths.Root, key)));

    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        var path = StoragePaths.Resolve(paths.Root, key);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }
}
