using System.ComponentModel.DataAnnotations;

namespace ratisparapi.Application.Options;

public sealed class ChatOptions
{
    public const string Section = "Chat";
    [Range(1, 4000)] public int MaxMessageLength { get; set; } = 2000;
    [Range(1, 20)] public int MaxAttachments { get; set; } = 10;
    [Range(0, 1440)] public int EditWindowMinutes { get; set; } = 15;
    [Range(0, 10080)] public int DeleteForEveryoneWindowMinutes { get; set; } = 60;
    /// <summary>GIF messages must be https URLs on one of these hosts (GIFs are hot-linked from the provider, not uploaded).</summary>
    public string[] AllowedGifHosts { get; set; } = ["media.giphy.com", "i.giphy.com", "media.tenor.com"];
    [Range(1, 600)] public int HubMessagesPerMinute { get; set; } = 60;
    [Range(1, 600)] public int HubTypingEventsPerMinute { get; set; } = 120;
}

public sealed class LikesOptions
{
    public const string Section = "Likes";
    /// <summary>Rewind is limited to the most recent interaction within this window.</summary>
    [Range(1, 10080)] public int RewindWindowMinutes { get; set; } = 1440;
}
