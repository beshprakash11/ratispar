using FluentValidation;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Options;

namespace ratisparapi.Application.Features.Profiles;

public sealed class UpdateProfileValidator : AbstractValidator<UpdateProfileDto>
{
    public UpdateProfileValidator()
    {
        RuleFor(x => x.DisplayName).NotEmpty().MaximumLength(50).When(x => x.DisplayName is not null);
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(50).When(x => x.FirstName is not null);
        RuleFor(x => x.LastName).MaximumLength(50);
        RuleFor(x => x.Bio).MaximumLength(1000);
        RuleFor(x => x.Occupation).MaximumLength(100);
        RuleFor(x => x.Education).MaximumLength(100);
        RuleFor(x => x.HeightCm).InclusiveBetween(100, 250).When(x => x.HeightCm.HasValue);
        RuleFor(x => x.Gender).IsInEnum().When(x => x.Gender.HasValue);
        RuleFor(x => x.RelationshipGoal).IsInEnum().When(x => x.RelationshipGoal.HasValue);
        RuleFor(x => x.Smoking).IsInEnum().When(x => x.Smoking.HasValue);
        RuleFor(x => x.Drinking).IsInEnum().When(x => x.Drinking.HasValue);
        RuleFor(x => x.Exercise).IsInEnum().When(x => x.Exercise.HasValue);
        RuleFor(x => x.Pets).IsInEnum().When(x => x.Pets.HasValue);
        RuleFor(x => x.FamilyPlans).IsInEnum().When(x => x.FamilyPlans.HasValue);
        RuleFor(x => x.ProfileVisibility).IsInEnum().When(x => x.ProfileVisibility.HasValue);
    }
}

public sealed class UserSettingsValidator : AbstractValidator<UserSettingsDto>
{
    public UserSettingsValidator()
    {
        RuleFor(x => x.DistanceUnit).IsInEnum();
        RuleFor(x => x.Language).NotEmpty().MaximumLength(10).Matches("^[a-zA-Z]{2,3}(-[a-zA-Z0-9]{2,4})?$");
    }
}

public sealed class UpdateLocationValidator : AbstractValidator<UpdateLocationDto>
{
    public UpdateLocationValidator()
    {
        RuleFor(x => x.Latitude).InclusiveBetween(-90, 90);
        RuleFor(x => x.Longitude).InclusiveBetween(-180, 180);
        RuleFor(x => x.City).MaximumLength(100);
        RuleFor(x => x.Country).MaximumLength(100);
        RuleFor(x => x.CountryCode).Length(2).Matches("^[A-Za-z]{2}$").When(x => x.CountryCode is not null);
    }
}

public sealed class UserPreferencesValidator : AbstractValidator<UserPreferencesDto>
{
    public UserPreferencesValidator(IOptions<DatingOptions> options, IOptions<AuthOptions> auth)
    {
        var minAge = auth.Value.MinimumAge;
        RuleFor(x => x.MinAge).InclusiveBetween(minAge, 120);
        RuleFor(x => x.MaxAge).InclusiveBetween(minAge, 120).GreaterThanOrEqualTo(x => x.MinAge);
        RuleFor(x => x.MaxDistanceKm).InclusiveBetween(1, options.Value.MaxDistanceKm);
        RuleFor(x => x.PreferredGenders).NotNull().Must(g => g.Count <= 5 && g.Distinct().Count() == g.Count)
            .WithMessage("Preferred genders must be distinct.");
        RuleForEach(x => x.PreferredGenders).IsInEnum();
        RuleFor(x => x.RelationshipGoalFilter).IsInEnum().When(x => x.RelationshipGoalFilter.HasValue);
    }
}

public sealed class SetInterestsValidator : AbstractValidator<SetInterestsDto>
{
    public SetInterestsValidator(IOptions<DatingOptions> options) =>
        RuleFor(x => x.InterestIds).NotNull()
            .Must(i => i.Count <= options.Value.MaxInterests).WithMessage($"Choose at most {options.Value.MaxInterests} interests.")
            .Must(i => i.Distinct().Count() == i.Count).WithMessage("Interests must be distinct.");
}

public sealed class SetLanguagesValidator : AbstractValidator<SetLanguagesDto>
{
    public SetLanguagesValidator(IOptions<DatingOptions> options) =>
        RuleFor(x => x.LanguageIds).NotNull()
            .Must(i => i.Count <= options.Value.MaxLanguages).WithMessage($"Choose at most {options.Value.MaxLanguages} languages.")
            .Must(i => i.Distinct().Count() == i.Count).WithMessage("Languages must be distinct.");
}

public sealed class SetPromptAnswersValidator : AbstractValidator<SetPromptAnswersDto>
{
    public SetPromptAnswersValidator(IOptions<DatingOptions> options)
    {
        RuleFor(x => x.Answers).NotNull()
            .Must(a => a.Count <= options.Value.MaxPrompts).WithMessage($"Answer at most {options.Value.MaxPrompts} prompts.")
            .Must(a => a.Select(p => p.PromptId).Distinct().Count() == a.Count).WithMessage("Each prompt can be answered once.");
        RuleForEach(x => x.Answers).ChildRules(a =>
        {
            a.RuleFor(p => p.PromptId).NotEmpty();
            a.RuleFor(p => p.Answer).NotEmpty().MaximumLength(300);
        });
    }
}

public sealed class DeleteAccountValidator : AbstractValidator<DeleteAccountDto>
{
    public DeleteAccountValidator()
    {
        RuleFor(x => x.Password).MaximumLength(128);
        RuleFor(x => x.Reason).MaximumLength(500);
    }
}
