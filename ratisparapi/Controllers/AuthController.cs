using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ratisparapi.Application.Common;
using ratisparapi.Application.Features.Auth;
using ratisparapi.Web;

namespace ratisparapi.Controllers;

[Route(RoutePrefix + "/auth")]
[EnableRateLimiting(RateLimitPolicies.Auth)]
public sealed class AuthController(IAuthService auth) : ApiControllerBase
{
    /// <summary>Create an account (18+ only). Sends an email verification link.</summary>
    [HttpPost("register"), AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<RegisterResponseDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Register(RegisterRequestDto request, CancellationToken ct)
    {
        var result = await auth.RegisterAsync(request, CurrentUser.Request, ct);
        return StatusCode(StatusCodes.Status201Created, ApiResponse.Ok(result,
            result.EmailConfirmationRequired ? "Account created. Check your email to verify your address." : "Account created."));
    }

    /// <summary>Sign in with email or username and password. Accounts with MFA must include mfaCode.</summary>
    [HttpPost("login"), AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<AuthResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Login(LoginRequestDto request, CancellationToken ct) =>
        OkResponse(await auth.LoginAsync(request, CurrentUser.Request, ct));

    /// <summary>Exchange a refresh token for a new access/refresh pair. The old refresh token becomes invalid.</summary>
    [HttpPost("refresh-token"), AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<AuthResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Refresh(RefreshTokenRequestDto request, CancellationToken ct) =>
        OkResponse(await auth.RefreshAsync(request, CurrentUser.Request, ct));

    /// <summary>Revoke the current session.</summary>
    [HttpPost("logout"), Authorize]
    public async Task<IActionResult> Logout([FromBody] LogoutRequestDto? request, CancellationToken ct)
    {
        await auth.LogoutAsync(UserId, CurrentUser.SessionId, request?.RefreshToken, ct);
        return OkMessage("Signed out.");
    }

    /// <summary>Revoke every session of the current user on all devices.</summary>
    [HttpPost("logout-all"), Authorize]
    public async Task<IActionResult> LogoutAll(CancellationToken ct)
    {
        await auth.LogoutAllAsync(UserId, ct);
        return OkMessage("Signed out of all devices.");
    }

    [HttpPost("verify-email"), AllowAnonymous]
    public async Task<IActionResult> VerifyEmail(VerifyEmailRequestDto request, CancellationToken ct)
    {
        await auth.VerifyEmailAsync(request, ct);
        return OkMessage("Email address verified.");
    }

    /// <summary>Always returns 200 to avoid revealing whether an account exists.</summary>
    [HttpPost("resend-verification"), AllowAnonymous]
    public async Task<IActionResult> ResendVerification(ResendVerificationRequestDto request, CancellationToken ct)
    {
        await auth.ResendVerificationAsync(request.Email, ct);
        return OkMessage("If the account exists and is unverified, a new verification email has been sent.");
    }

    /// <summary>Always returns 200 to avoid revealing whether an account exists.</summary>
    [HttpPost("forgot-password"), AllowAnonymous]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequestDto request, CancellationToken ct)
    {
        await auth.ForgotPasswordAsync(request.Email, ct);
        return OkMessage("If an account exists for this email, a reset link has been sent.");
    }

    /// <summary>Reset the password with the emailed token. Signs out all devices.</summary>
    [HttpPost("reset-password"), AllowAnonymous]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequestDto request, CancellationToken ct)
    {
        await auth.ResetPasswordAsync(request, ct);
        return OkMessage("Password reset. Please sign in again.");
    }

    /// <summary>Change password. Other sessions are signed out; the current one stays active.</summary>
    [HttpPost("change-password"), Authorize]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequestDto request, CancellationToken ct)
    {
        await auth.ChangePasswordAsync(UserId, CurrentUser.SessionId, request, ct);
        return OkMessage("Password changed.");
    }

    /// <summary>Sign in with a Google ID token. First-time sign-in requires dateOfBirth and consent versions.</summary>
    [HttpPost("google"), AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<AuthResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Google(ExternalLoginRequestDto request, CancellationToken ct) =>
        OkResponse(await auth.ExternalLoginAsync("google", request, CurrentUser.Request, ct));

    /// <summary>Sign in with an Apple identity token. First-time sign-in requires dateOfBirth and consent versions.</summary>
    [HttpPost("apple"), AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<AuthResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Apple(ExternalLoginRequestDto request, CancellationToken ct) =>
        OkResponse(await auth.ExternalLoginAsync("apple", request, CurrentUser.Request, ct));

    /// <summary>Get (or create) the TOTP authenticator key. Required for staff accounts.</summary>
    [HttpGet("mfa/setup"), Authorize]
    [ProducesResponseType(typeof(ApiResponse<MfaSetupResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> MfaSetup(CancellationToken ct) => OkResponse(await auth.GetMfaSetupAsync(UserId, ct));

    /// <summary>Enable TOTP MFA by confirming a code. Returns one-time recovery codes.</summary>
    [HttpPost("mfa/enable"), Authorize]
    [ProducesResponseType(typeof(ApiResponse<MfaEnableResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> MfaEnable(MfaEnableRequestDto request, CancellationToken ct) =>
        OkResponse(await auth.EnableMfaAsync(UserId, request.Code, ct), "Two-factor authentication enabled. Store the recovery codes safely.");
}
