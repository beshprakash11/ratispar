namespace ratisparapi.Core.Models.Domain;

/// <summary>
/// Time-ordered Guids laid out for SQL Server's uniqueidentifier sort order (bytes 10-15 are most significant),
/// so clustered primary-key inserts stay append-only instead of fragmenting the index.
/// </summary>
public static class SequentialGuid
{
    public static Guid NewId()
    {
        Span<byte> v7 = stackalloc byte[16];
        Guid.CreateVersion7().TryWriteBytes(v7, bigEndian: true, out _);
        Span<byte> result = stackalloc byte[16];
        v7.Slice(6, 10).CopyTo(result);          // random + version bits first
        v7.Slice(0, 6).CopyTo(result.Slice(10)); // 48-bit millisecond timestamp last
        return new Guid(result, bigEndian: true);
    }
}
