using ratisparapi.Application.Abstractions;
using ratisparapi.Core.Exceptions;

namespace ratisparapi.Infrastructure.Storage;

/// <summary>Streams upload bytes to files under Storage/Temporary. Writes are bounded so a client cannot exceed its declared size.</summary>
public sealed class LocalUploadTempStore(StoragePaths paths) : IUploadTempStore
{
    public string RootDirectory => paths.TemporaryRoot;

    public string GetPath(string tempKey) => StoragePaths.Resolve(paths.TemporaryRoot, tempKey);

    public async Task<long> WriteAsync(string tempKey, long offset, Stream data, long maxEndExclusive, CancellationToken ct = default)
    {
        var path = GetPath(tempKey);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite, 81920, FileOptions.Asynchronous);
        file.Seek(offset, SeekOrigin.Begin);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await data.ReadAsync(buffer, ct)) > 0)
        {
            if (offset + total + read > maxEndExclusive)
                throw new PayloadTooLargeException("The uploaded data is larger than declared.");
            await file.WriteAsync(buffer.AsMemory(0, read), ct);
            total += read;
        }
        await file.FlushAsync(ct);
        return total;
    }

    public long GetLength(string tempKey)
    {
        var path = GetPath(tempKey);
        return File.Exists(path) ? new FileInfo(path).Length : 0;
    }

    public void Delete(string tempKey)
    {
        var path = GetPath(tempKey);
        if (File.Exists(path)) File.Delete(path);
    }

    public string Quarantine(string tempKey)
    {
        var key = $"{DateTime.UtcNow:yyyyMMdd}/{Guid.NewGuid():N}.bin";
        var target = StoragePaths.Resolve(paths.QuarantineRoot, key);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Move(GetPath(tempKey), target);
        return key;
    }

    public long AvailableFreeSpace
    {
        get
        {
            try { return new DriveInfo(Path.GetPathRoot(paths.Root)!).AvailableFreeSpace; }
            catch { return long.MaxValue; } // unknown volume type: do not block uploads
        }
    }

    public string NewScratchPath(string extension)
    {
        var dir = Path.Combine(paths.TemporaryRoot, "scratch");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, $"{Guid.NewGuid():N}{extension}");
    }
}
