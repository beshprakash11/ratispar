using Microsoft.Extensions.Options;
using ratisparapi.Application.Features.Auth;
using ratisparapi.Application.Features.Chat;
using ratisparapi.Application.Features.Profiles;
using ratisparapi.Application.Options;
using ratisparapi.Core.Enums;

namespace ratisparapi.Tests.Unit;

public sealed class ValidationTests
{
    private static readonly IOptions<AuthOptions> Auth = Options.Create(new AuthOptions());

    private static RegisterRequestDto Valid(DateOnly dob, string password = "Str0ng!Pass") =>
        new("alice@example.com", "alice_1", password, "Alice", null, dob, Gender.Woman, "1.0", "1.0", true, false, null);

    [Fact]
    public void Registration_rejects_users_under_18()
    {
        var v = new RegisterRequestValidator(Auth, TimeProvider.System);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        Assert.False(v.Validate(Valid(today.AddYears(-18).AddDays(1))).IsValid);
        Assert.True(v.Validate(Valid(today.AddYears(-18))).IsValid);
    }

    [Theory]
    [InlineData("short1!")]
    [InlineData("alllowercase1!")]
    [InlineData("NoDigits!!")]
    [InlineData("NoSymbol123")]
    public void Registration_rejects_weak_passwords(string password)
    {
        var v = new RegisterRequestValidator(Auth, TimeProvider.System);
        Assert.False(v.Validate(Valid(new DateOnly(1995, 1, 1), password)).IsValid);
    }

    [Fact]
    public void Registration_requires_current_terms_versions()
    {
        var v = new RegisterRequestValidator(Auth, TimeProvider.System);
        var dto = Valid(new DateOnly(1995, 1, 1)) with { AcceptedTermsVersion = "0.9" };
        Assert.False(v.Validate(dto).IsValid);
    }

    [Fact]
    public void Preferences_reject_minimum_age_below_18_and_inverted_ranges()
    {
        var v = new UserPreferencesValidator(Options.Create(new DatingOptions()), Auth);
        Assert.False(v.Validate(new UserPreferencesDto(17, 30, 50, [], false, false, null, false)).IsValid);
        Assert.False(v.Validate(new UserPreferencesDto(30, 25, 50, [], false, false, null, false)).IsValid);
        Assert.False(v.Validate(new UserPreferencesDto(20, 30, 50, [Gender.Man, Gender.Man], false, false, null, false)).IsValid);
        Assert.True(v.Validate(new UserPreferencesDto(20, 30, 50, [Gender.Man, Gender.Woman], false, false, null, false)).IsValid);
    }

    [Fact]
    public void Location_rejects_invalid_coordinates()
    {
        var v = new UpdateLocationValidator();
        Assert.False(v.Validate(new UpdateLocationDto(91, 0, null, null, null)).IsValid);
        Assert.False(v.Validate(new UpdateLocationDto(0, 181, null, null, null)).IsValid);
        Assert.True(v.Validate(new UpdateLocationDto(52.52, 13.40, "Berlin", "Germany", "DE")).IsValid);
    }

    [Fact]
    public void Messages_cannot_impersonate_system_messages_or_exceed_limits()
    {
        var v = new SendMessageValidator(Options.Create(new ChatOptions { MaxMessageLength = 10, MaxAttachments = 2 }));
        Assert.False(v.Validate(new SendMessageDto(Guid.NewGuid(), MessageType.System, "hi", null, null)).IsValid);
        Assert.False(v.Validate(new SendMessageDto(Guid.NewGuid(), MessageType.Text, new string('a', 11), null, null)).IsValid);
        Assert.False(v.Validate(new SendMessageDto(Guid.NewGuid(), MessageType.MultipleImages, null, null, [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()])).IsValid);
        Assert.False(v.Validate(new SendMessageDto(Guid.Empty, MessageType.Text, "hi", null, null)).IsValid);
        Assert.True(v.Validate(new SendMessageDto(Guid.NewGuid(), MessageType.Text, "hi", null, null)).IsValid);
    }
}
