namespace ratisparapi.Core.Enums;

public enum MediaKind { Image = 0, Video = 1, Audio = 2 }

public enum MediaPurpose
{
    ProfilePhoto = 0, ProfileVideo = 1, ProfileVoiceIntro = 2,
    ChatImage = 10, ChatVideo = 11, ChatAudio = 12, VoiceNote = 13,
    VerificationSelfie = 20, VerificationDocument = 21,
    ReportEvidence = 30
}

public enum MediaStatus
{
    PendingUpload = 0, Uploading = 1, Uploaded = 2, Processing = 3, PendingModeration = 4,
    Ready = 5, Rejected = 6, Failed = 7, Deleted = 8
}

public enum MediaVariantType { Thumbnail = 0, Small = 1, Medium = 2, Large = 3, Playback = 4, Poster = 5 }

public enum ModerationDecision { Pending = 0, Approved = 1, Rejected = 2, NeedsReview = 3 }
