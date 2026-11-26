using System.Buffers.Text;
using System.Text;
using ratisparapi.Core.Exceptions;

namespace ratisparapi.Application.Common;

/// <summary>Opaque keyset cursor: (timestamp ticks, id). Encoded as base64url so clients cannot depend on its shape.</summary>
public readonly record struct KeysetCursor(DateTime Timestamp, Guid Id)
{
    public string Encode()
    {
        var raw = $"{Timestamp.Ticks}:{Id:N}";
        return Base64Url.EncodeToString(Encoding.UTF8.GetBytes(raw));
    }

    public static KeysetCursor? Decode(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor)) return null;
        try
        {
            var raw = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(cursor));
            var parts = raw.Split(':');
            if (parts.Length == 2 && long.TryParse(parts[0], out var ticks) && Guid.TryParseExact(parts[1], "N", out var id))
                return new KeysetCursor(new DateTime(ticks, DateTimeKind.Utc), id);
        }
        catch (FormatException) { }
        throw new RequestValidationException("cursor", "The cursor is invalid.");
    }
}

/// <summary>Opaque cursor for score-ordered lists (e.g. discovery): (score, id).</summary>
public readonly record struct ScoreCursor(double Score, Guid Id)
{
    public string Encode() => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(
        $"{Score.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}:{Id:N}"));

    public static ScoreCursor? Decode(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor)) return null;
        try
        {
            var raw = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(cursor));
            var parts = raw.Split(':');
            if (parts.Length == 2
                && double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var s)
                && Guid.TryParseExact(parts[1], "N", out var id))
                return new ScoreCursor(s, id);
        }
        catch (FormatException) { }
        throw new RequestValidationException("cursor", "The cursor is invalid.");
    }
}

public static class PageSize
{
    public const int Default = 20;
    public const int Max = 100;
    public static int Clamp(int? requested) => Math.Clamp(requested ?? Default, 1, Max);
}
