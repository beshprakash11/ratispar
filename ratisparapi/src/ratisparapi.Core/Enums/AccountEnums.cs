namespace ratisparapi.Core.Enums;

public enum VerificationType { Email = 0, Phone = 1, Selfie = 2, ProfilePhoto = 3, Age = 4, Identity = 5 }

public enum VerificationStatus { Pending = 0, UnderReview = 1, Approved = 2, Rejected = 3, Expired = 4 }

public enum ConsentType
{
    TermsOfService = 0, PrivacyPolicy = 1, SensitiveDataProcessing = 2, LocationProcessing = 3, MarketingCommunications = 4
}

public enum DeletionRequestStatus { Pending = 0, Cancelled = 1, Completed = 2 }

public enum DataExportStatus { Pending = 0, Processing = 1, Ready = 2, Failed = 3, Expired = 4 }

public enum DevicePlatform { Android = 0, iOS = 1, Web = 2 }

public enum LoginProvider { Password = 0, Google = 1, Apple = 2, RefreshToken = 3 }
