using System.Buffers.Text;
using System.Text.Json;
using ratisparapi.Core.Exceptions;

namespace ratisparapi.Application.Common;

/// <summary>
/// Opaque keyset cursor for time-ordered lists: the timestamp of the last item plus the ids of items sharing that timestamp,
/// so ties are neither skipped nor repeated (Guid ordering is never compared in SQL).
/// Query pattern (descending): <c>t &lt; cursor.Timestamp || (t == cursor.Timestamp &amp;&amp; !cursor.TieIds.Contains(id))</c>.
/// </summary>
public sealed record TimeCursor(DateTime Timestamp, Guid[] TieIds)
{
    public string Encode() => Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new Wire(Timestamp.Ticks, TieIds)));

    public static TimeCursor? Decode(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor)) return null;
        try
        {
            var w = JsonSerializer.Deserialize<Wire>(Base64Url.DecodeFromChars(cursor));
            if (w is { Ids: { Length: <= 200 } })
                return new TimeCursor(new DateTime(w.T, DateTimeKind.Utc), w.Ids);
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentOutOfRangeException) { }
        throw new RequestValidationException("cursor", "The cursor is invalid.");
    }

    /// <summary>Builds the cursor for the next page from the page just returned (already trimmed to the page size).</summary>
    public static string? Next<T>(IReadOnlyList<T> page, bool hasMore, Func<T, DateTime> timestamp, Func<T, Guid> id, TimeCursor? previous)
    {
        if (!hasMore || page.Count == 0) return null;
        var lastTs = timestamp(page[^1]);
        var ties = page.Where(p => timestamp(p) == lastTs).Select(id);
        if (previous is not null && previous.Timestamp == lastTs) ties = ties.Concat(previous.TieIds);
        return new TimeCursor(lastTs, ties.Distinct().ToArray()).Encode();
    }

    private sealed record Wire(long T, Guid[] Ids);
}
