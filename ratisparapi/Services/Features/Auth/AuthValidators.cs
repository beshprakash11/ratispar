using FluentValidation;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Options;

namespace ratisparapi.Application.Features.Auth;

internal static class PasswordRules
{
    public static IRuleBuilderOptions<T, string> StrongPassword<T>(this IRuleBuilder<T, string> rule, int minLength) =>
        rule.NotEmpty()
            .MinimumLength(minLength)
            .MaximumLength(128)
            .Matches("[A-Z]").WithMessage("Password must contain an uppercase letter.")
            .Matches("[a-z]").WithMessage("Password must contain a lowercase letter.")
            .Matches("[0-9]").WithMessage("Password must contain a digit.")
            .Matches("[^a-zA-Z0-9]").WithMessage("Password must contain a symbol.");
}

public sealed class DeviceInfoValidator : AbstractValidator<DeviceInfoDto>
{
    public DeviceInfoValidator()
    {
        RuleFor(x => x.DeviceIdentifier).MaximumLength(128);
        RuleFor(x => x.DeviceName).MaximumLength(100);
        RuleFor(x => x.AppVersion).MaximumLength(32);
        RuleFor(x => x.Platform).IsInEnum();
    }
}

public sealed class RegisterRequestValidator : AbstractValidator<RegisterRequestDto>
{
    public RegisterRequestValidator(IOptions<AuthOptions> options, TimeProvider clock)
    {
        var o = options.Value;
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.UserName).NotEmpty().Length(3, 30)
            .Matches("^[a-zA-Z0-9._]+$").WithMessage("Username may contain letters, digits, '.' and '_' only.");
        RuleFor(x => x.Password).StrongPassword(o.PasswordMinLength);
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(50);
        RuleFor(x => x.LastName).MaximumLength(50);
        RuleFor(x => x.Gender).IsInEnum();
        RuleFor(x => x.DateOfBirth)
            .Must(d => d > new DateOnly(1900, 1, 1)).WithMessage("Date of birth is invalid.")
            .Must(d => d <= DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).AddYears(-o.MinimumAge))
            .WithMessage($"You must be at least {o.MinimumAge} years old.").WithErrorCode("UNDERAGE");
        RuleFor(x => x.AcceptedTermsVersion).Equal(o.CurrentTermsVersion)
            .WithMessage("You must accept the current terms of service.");
        RuleFor(x => x.AcceptedPrivacyVersion).Equal(o.CurrentPrivacyVersion)
            .WithMessage("You must accept the current privacy policy.");
        RuleFor(x => x.Device!).SetValidator(new DeviceInfoValidator()).When(x => x.Device is not null);
    }
}

public sealed class LoginRequestValidator : AbstractValidator<LoginRequestDto>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Login).NotEmpty().MaximumLength(256);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(128);
        RuleFor(x => x.MfaCode).MaximumLength(16);
        RuleFor(x => x.Device!).SetValidator(new DeviceInfoValidator()).When(x => x.Device is not null);
    }
}

public sealed class RefreshTokenRequestValidator : AbstractValidator<RefreshTokenRequestDto>
{
    public RefreshTokenRequestValidator() => RuleFor(x => x.RefreshToken).NotEmpty().MaximumLength(256);
}

public sealed class VerifyEmailRequestValidator : AbstractValidator<VerifyEmailRequestDto>
{
    public VerifyEmailRequestValidator()
    {
        RuleFor(x => x.UserId).NotEmpty();
        RuleFor(x => x.Token).NotEmpty().MaximumLength(2048);
    }
}

public sealed class EmailOnlyValidator : AbstractValidator<ResendVerificationRequestDto>
{
    public EmailOnlyValidator() => RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
}

public sealed class ForgotPasswordRequestValidator : AbstractValidator<ForgotPasswordRequestDto>
{
    public ForgotPasswordRequestValidator() => RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
}

public sealed class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequestDto>
{
    public ResetPasswordRequestValidator(IOptions<AuthOptions> options)
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.Token).NotEmpty().MaximumLength(2048);
        RuleFor(x => x.NewPassword).StrongPassword(options.Value.PasswordMinLength);
    }
}

public sealed class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequestDto>
{
    public ChangePasswordRequestValidator(IOptions<AuthOptions> options)
    {
        RuleFor(x => x.CurrentPassword).NotEmpty().MaximumLength(128);
        RuleFor(x => x.NewPassword).StrongPassword(options.Value.PasswordMinLength)
            .NotEqual(x => x.CurrentPassword).WithMessage("The new password must differ from the current password.");
    }
}

public sealed class ExternalLoginRequestValidator : AbstractValidator<ExternalLoginRequestDto>
{
    public ExternalLoginRequestValidator()
    {
        RuleFor(x => x.IdToken).NotEmpty().MaximumLength(8192);
        RuleFor(x => x.Nonce).MaximumLength(256);
        RuleFor(x => x.FirstName).MaximumLength(50);
        RuleFor(x => x.Gender).IsInEnum().When(x => x.Gender.HasValue);
        RuleFor(x => x.Device!).SetValidator(new DeviceInfoValidator()).When(x => x.Device is not null);
    }
}

public sealed class MfaEnableRequestValidator : AbstractValidator<MfaEnableRequestDto>
{
    public MfaEnableRequestValidator() => RuleFor(x => x.Code).NotEmpty().Length(6, 8);
}
