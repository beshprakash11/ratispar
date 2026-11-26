namespace ratisparapi.Core.Enums;

public enum ReportReason
{
    FakeProfile = 0, Harassment = 1, Spam = 2, Scam = 3, Impersonation = 4, Underage = 5,
    InappropriateImage = 6, InappropriateVideo = 7, InappropriateAudio = 8, ThreateningBehavior = 9,
    InappropriateMessage = 10, Other = 99
}

public enum ReportStatus { Open = 0, UnderReview = 1, ActionTaken = 2, Dismissed = 3 }

public enum ModerationActionType
{
    Warning = 0, ContentRemoval = 1, Suspension = 2, Ban = 3, Unban = 4,
    MediaApproved = 5, MediaRejected = 6, VerificationApproved = 7, VerificationRejected = 8,
    AppealGranted = 9, AppealDenied = 10, ReportDismissed = 11
}

public enum BanType { Temporary = 0, Permanent = 1 }

public enum AppealStatus { Pending = 0, Granted = 1, Denied = 2 }
