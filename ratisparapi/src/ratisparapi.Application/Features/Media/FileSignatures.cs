using System.Text;
using ratisparapi.Core.Enums;

namespace ratisparapi.Application.Features.Media;

public sealed record DetectedFileType(MediaKind Kind, string Format, string CanonicalContentType);

/// <summary>
/// Identifies files by their magic bytes. The declared Content-Type and file name are never trusted;
/// ffprobe/decoders validate the full structure later in processing.
/// </summary>
public static class FileSignatures
{
    public static async Task<DetectedFileType?> DetectAsync(string path, CancellationToken ct = default)
    {
        var header = new byte[64];
        int read;
        await using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous))
            read = await fs.ReadAsync(header.AsMemory(0, header.Length), ct);
        return Detect(header.AsSpan(0, read));
    }

    public static DetectedFileType? Detect(ReadOnlySpan<byte> h)
    {
        if (h.Length < 12) return null;
        if (h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF) return new(MediaKind.Image, "jpeg", "image/jpeg");
        if (h[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return new(MediaKind.Image, "png", "image/png");
        if (Ascii(h, 0, "RIFF") && Ascii(h, 8, "WEBP")) return new(MediaKind.Image, "webp", "image/webp");
        if (Ascii(h, 0, "RIFF") && Ascii(h, 8, "WAVE")) return new(MediaKind.Audio, "wav", "audio/wav");
        if (Ascii(h, 0, "OggS")) return new(MediaKind.Audio, "ogg", "audio/ogg");
        if (h[0] == 0x1A && h[1] == 0x45 && h[2] == 0xDF && h[3] == 0xA3) return new(MediaKind.Video, "webm", "video/webm");
        if (Ascii(h, 4, "ftyp"))
        {
            var brand = Encoding.ASCII.GetString(h.Slice(8, 4));
            if (brand.StartsWith("M4A", StringComparison.Ordinal) || brand.StartsWith("M4B", StringComparison.Ordinal))
                return new(MediaKind.Audio, "m4a", "audio/mp4");
            if (brand == "qt  ") return new(MediaKind.Video, "mov", "video/quicktime");
            return new(MediaKind.Video, "mp4", "video/mp4"); // isom, mp41, mp42, avc1, iso5, 3gp*, ... (audio-only MP4 is resolved by ffprobe)
        }
        if (Ascii(h, 0, "ID3")) return new(MediaKind.Audio, "mp3", "audio/mpeg");
        if (h[0] == 0xFF && (h[1] & 0xF6) == 0xF0) return new(MediaKind.Audio, "aac", "audio/aac");   // ADTS
        if (h[0] == 0xFF && (h[1] & 0xE0) == 0xE0) return new(MediaKind.Audio, "mp3", "audio/mpeg"); // MPEG audio frame sync
        return null;
    }

    public static MediaKind KindForPurpose(MediaPurpose purpose) => purpose switch
    {
        MediaPurpose.ProfileVideo or MediaPurpose.ChatVideo => MediaKind.Video,
        MediaPurpose.ProfileVoiceIntro or MediaPurpose.ChatAudio or MediaPurpose.VoiceNote => MediaKind.Audio,
        _ => MediaKind.Image
    };

    /// <summary>Folder layout under the storage root.</summary>
    public static string FolderForPurpose(MediaPurpose purpose) => purpose switch
    {
        MediaPurpose.ProfilePhoto => "Images/Profiles",
        MediaPurpose.ChatImage => "Images/Chats",
        MediaPurpose.ProfileVideo => "Videos/Profiles",
        MediaPurpose.ChatVideo => "Videos/Chats",
        MediaPurpose.ProfileVoiceIntro => "Audio/Profiles",
        MediaPurpose.VoiceNote => "Audio/VoiceNotes",
        MediaPurpose.ChatAudio => "Audio/Chats",
        MediaPurpose.VerificationSelfie or MediaPurpose.VerificationDocument => "Verification",
        MediaPurpose.ReportEvidence => "Reports",
        _ => "Other"
    };

    public static bool IsProfile(MediaPurpose p) => p is MediaPurpose.ProfilePhoto or MediaPurpose.ProfileVideo or MediaPurpose.ProfileVoiceIntro;
    public static bool IsChat(MediaPurpose p) => p is MediaPurpose.ChatImage or MediaPurpose.ChatVideo or MediaPurpose.ChatAudio or MediaPurpose.VoiceNote;
    public static bool IsRestricted(MediaPurpose p) => p is MediaPurpose.VerificationSelfie or MediaPurpose.VerificationDocument or MediaPurpose.ReportEvidence;

    private static bool Ascii(ReadOnlySpan<byte> h, int offset, string s)
    {
        if (h.Length < offset + s.Length) return false;
        for (var i = 0; i < s.Length; i++) if (h[offset + i] != (byte)s[i]) return false;
        return true;
    }
}
