using ratisparapi.Core.Enums;

namespace ratisparapi.Application.Features.Auth;

public sealed record DeviceInfoDto(string? DeviceIdentifier, string? DeviceName, DevicePlatform? Platform, string? AppVersion);

public sealed record RegisterRequestDto(
    string Email,
    string UserName,
    string Password,
    string FirstName,
    string? LastName,
    DateOnly DateOfBirth,
    Gender Gender,
    string AcceptedTermsVersion,
    string AcceptedPrivacyVersion,
    bool ConsentToSensitiveDataProcessing,
    bool ConsentToMarketing,
    DeviceInfoDto? Device);

public sealed record RegisterResponseDto(Guid UserId, bool EmailConfirmationRequired, AuthResponseDto? Auth);

public sealed record LoginRequestDto(string Login, string Password, string? MfaCode, DeviceInfoDto? Device);

public sealed record AuthUserDto(Guid Id, string UserName, string Email, string DisplayName, bool EmailConfirmed,
    AccountStatus AccountStatus, IReadOnlyList<string> Roles, bool MfaEnabled);

public sealed record AuthResponseDto(
    string AccessToken,
    DateTime AccessTokenExpiresAt,
    string RefreshToken,
    DateTime RefreshTokenExpiresAt,
    string TokenType,
    AuthUserDto User);

public sealed record RefreshTokenRequestDto(string RefreshToken);
public sealed record LogoutRequestDto(string? RefreshToken);
public sealed record VerifyEmailRequestDto(Guid UserId, string Token);
public sealed record ResendVerificationRequestDto(string Email);
public sealed record ForgotPasswordRequestDto(string Email);
public sealed record ResetPasswordRequestDto(string Email, string Token, string NewPassword);
public sealed record ChangePasswordRequestDto(string CurrentPassword, string NewPassword);

/// <summary>
/// Sign in with Google/Apple. For a first-time sign-in DateOfBirth, Gender and the consent versions are required
/// (the providers do not supply a verified date of birth).
/// </summary>
public sealed record ExternalLoginRequestDto(
    string IdToken,
    string? Nonce,
    DateOnly? DateOfBirth,
    string? FirstName,
    Gender? Gender,
    string? AcceptedTermsVersion,
    string? AcceptedPrivacyVersion,
    bool ConsentToSensitiveDataProcessing,
    DeviceInfoDto? Device);

public sealed record MfaSetupResponseDto(string SharedKey, string AuthenticatorUri);
public sealed record MfaEnableRequestDto(string Code);
public sealed record MfaEnableResponseDto(IReadOnlyList<string> RecoveryCodes);
