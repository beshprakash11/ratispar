using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Options;

namespace ratisparapi.Infrastructure.Storage;

/// <summary>Resolves the storage root and guards every key against path traversal.</summary>
public sealed class StoragePaths
{
    public string Root { get; }
    public string TemporaryRoot { get; }
    public string QuarantineRoot { get; }

    public StoragePaths(IOptions<FileStorageOptions> options, IHostEnvironment env)
    {
        var root = options.Value.RootPath;
        Root = Path.GetFullPath(Path.IsPathRooted(root) ? root : Path.Combine(env.ContentRootPath, root));
        var webRoot = Path.GetFullPath(Path.Combine(env.ContentRootPath, "wwwroot"));
        if (IsUnder(Root, webRoot) || string.Equals(Root, webRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("FileStorage:RootPath must not be inside wwwroot.");
        TemporaryRoot = Path.Combine(Root, "Temporary");
        QuarantineRoot = Path.Combine(Root, "Quarantine");
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(TemporaryRoot);
        Directory.CreateDirectory(QuarantineRoot);
    }

    /// <summary>Maps a server-generated relative key to an absolute path inside <paramref name="baseDir"/>, rejecting anything that escapes it.</summary>
    public static string Resolve(string baseDir, string key)
    {
        if (string.IsNullOrWhiteSpace(key) || Path.IsPathRooted(key) || key.Contains("..") || key.Contains(':') || key.Contains('\0'))
            throw new InvalidOperationException("Invalid storage key.");
        var full = Path.GetFullPath(Path.Combine(baseDir, key.Replace('/', Path.DirectorySeparatorChar)));
        if (!IsUnder(full, baseDir)) throw new InvalidOperationException("Invalid storage key.");
        return full;
    }

    private static bool IsUnder(string path, string dir)
    {
        var d = dir.EndsWith(Path.DirectorySeparatorChar) ? dir : dir + Path.DirectorySeparatorChar;
        return path.StartsWith(d, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }
}
