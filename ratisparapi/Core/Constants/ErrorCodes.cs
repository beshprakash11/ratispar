namespace ratisparapi.Core.Constants;

public static class ErrorCodes
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string NotFound = "NOT_FOUND";
    public const string AccessDenied = "ACCESS_DENIED";
    public const string Unauthorized = "UNAUTHORIZED";
    public const string Conflict = "CONFLICT";
    public const string RateLimited = "RATE_LIMITED";
    public const string InternalError = "INTERNAL_ERROR";
    public const string ServiceUnavailable = "SERVICE_UNAVAILABLE";
    public const string FeatureDisabled = "FEATURE_DISABLED";
    public const string EntitlementRequired = "ENTITLEMENT_REQUIRED";
    public const string LimitReached = "LIMIT_REACHED";

    public const string InvalidCredentials = "INVALID_CREDENTIALS";
    public const string AccountLocked = "ACCOUNT_LOCKED";
    public const string EmailNotConfirmed = "EMAIL_NOT_CONFIRMED";
    public const string MfaRequired = "MFA_REQUIRED";
    public const string InvalidMfaCode = "INVALID_MFA_CODE";
    public const string InvalidToken = "INVALID_TOKEN";
    public const string TokenReused = "TOKEN_REUSED";
    public const string Underage = "UNDERAGE";
    public const string DateOfBirthRequired = "DATE_OF_BIRTH_REQUIRED";
    public const string DuplicateEmail = "DUPLICATE_EMAIL";
    public const string DuplicateUserName = "DUPLICATE_USERNAME";
    public const string AccountInactive = "ACCOUNT_INACTIVE";
    public const string AccountBanned = "ACCOUNT_BANNED";
    public const string AccountSuspended = "ACCOUNT_SUSPENDED";
    public const string ExternalProviderNotConfigured = "EXTERNAL_PROVIDER_NOT_CONFIGURED";

    public const string Blocked = "BLOCKED";
    public const string NotMatched = "NOT_MATCHED";
    public const string ConversationClosed = "CONVERSATION_CLOSED";
    public const string SelfAction = "SELF_ACTION";
    public const string ConsentRequired = "CONSENT_REQUIRED";
    public const string LocationRequired = "LOCATION_REQUIRED";
    public const string AccountNotActive = "ACCOUNT_NOT_ACTIVE";
    public const string ProfileUnavailable = "PROFILE_UNAVAILABLE";
    public const string AgeVerificationRequired = "AGE_VERIFICATION_REQUIRED";
    public const string CallUnavailable = "CALL_UNAVAILABLE";
    public const string Busy = "BUSY";
    public const string TermsAcceptanceRequired = "TERMS_ACCEPTANCE_REQUIRED";

    public const string MediaInvalid = "MEDIA_INVALID";
    public const string MediaTooLarge = "MEDIA_TOO_LARGE";
    public const string MediaUnsupported = "MEDIA_UNSUPPORTED_TYPE";
    public const string MediaNotReady = "MEDIA_NOT_READY";
    public const string QuotaExceeded = "QUOTA_EXCEEDED";
    public const string UploadExpired = "UPLOAD_EXPIRED";

    public const string WebhookSignatureInvalid = "WEBHOOK_SIGNATURE_INVALID";
    public const string ProviderNotConfigured = "PROVIDER_NOT_CONFIGURED";
}
