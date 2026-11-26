using FluentValidation;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Abstractions;
using ratisparapi.Application.Features.NotificationCenter;
using ratisparapi.Application.Options;
using ratisparapi.Core.Constants;
using ratisparapi.Core.Enums;
using ratisparapi.Core.Exceptions;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Application.Features.Safety;

public sealed record VerificationRequestDto(VerificationType Type, Guid EvidenceMediaId, string? Notes);
public sealed record VerificationDto(Guid Id, VerificationType Type, VerificationStatus Status, DateTime SubmittedAt, DateTime? ReviewedAt,
    string? RejectionReason, DateTime? ExpiresAt);
public sealed record StartPhoneVerificationDto(string PhoneNumber);
public sealed record ConfirmPhoneVerificationDto(string PhoneNumber, string Code);

public sealed class VerificationRequestValidator : AbstractValidator<VerificationRequestDto>
{
    public VerificationRequestValidator()
    {
        RuleFor(x => x.Type).Must(t => t is VerificationType.Selfie or VerificationType.ProfilePhoto or VerificationType.Age or VerificationType.Identity)
            .WithMessage("Use /auth/verify-email or the phone endpoints for email and phone verification.");
        RuleFor(x => x.EvidenceMediaId).NotEmpty();
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

public sealed class StartPhoneVerificationValidator : AbstractValidator<StartPhoneVerificationDto>
{
    public StartPhoneVerificationValidator() =>
        RuleFor(x => x.PhoneNumber).NotEmpty().Matches(@"^\+[1-9]\d{6,14}$").WithMessage("Use international format, e.g. +4915112345678.");
}

public sealed class ConfirmPhoneVerificationValidator : AbstractValidator<ConfirmPhoneVerificationDto>
{
    public ConfirmPhoneVerificationValidator()
    {
        RuleFor(x => x.PhoneNumber).NotEmpty().Matches(@"^\+[1-9]\d{6,14}$");
        RuleFor(x => x.Code).NotEmpty().Length(6);
    }
}

public interface IVerificationService
{
    Task<VerificationDto> SubmitAsync(Guid userId, VerificationRequestDto dto, CancellationToken ct);
    Task<IReadOnlyList<VerificationDto>> ListMineAsync(Guid userId, CancellationToken ct);
    Task StartPhoneAsync(Guid userId, string phoneNumber, CancellationToken ct);
    Task<VerificationDto> ConfirmPhoneAsync(Guid userId, ConfirmPhoneVerificationDto dto, CancellationToken ct);
    Task MarkUnderReviewAsync(Guid moderatorId, Guid verificationId, CancellationToken ct);
    Task<VerificationDto> ReviewAsync(Guid moderatorId, Guid verificationId, bool approve, string? reason, CancellationToken ct);
}

/// <summary>
/// Selfie, photo, age and identity checks are reviewed manually by moderators (no automated provider is assumed or simulated).
/// Badges are only set after an approval. Evidence lives in the restricted Verification storage area and is purged after the decision.
/// </summary>
public sealed class VerificationService(
    IAppDbContext db,
    UserManager<Users> userManager,
    ISmsSender sms,
    INotificationService notifications,
    IAuditLogger audit,
    TimeProvider clock,
    IOptions<VerificationOptions> options) : IVerificationService
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<VerificationDto> SubmitAsync(Guid userId, VerificationRequestDto dto, CancellationToken ct)
    {
        var expectedPurposes = dto.Type is VerificationType.Selfie or VerificationType.ProfilePhoto
            ? new[] { MediaPurpose.VerificationSelfie }
            : [MediaPurpose.VerificationDocument, MediaPurpose.VerificationSelfie];
        var media = await db.MediaFiles.AsNoTracking().Where(m => m.Id == dto.EvidenceMediaId && m.OwnerId == userId)
            .Select(m => new { m.Purpose, m.Status }).FirstOrDefaultAsync(ct);
        if (media is null || !expectedPurposes.Contains(media.Purpose))
            throw new RequestValidationException("evidenceMediaId", "Upload the evidence with a verification purpose first.");
        if (media.Status is not (MediaStatus.Ready or MediaStatus.PendingModeration))
            throw new BusinessRuleException("The evidence file is still processing or was rejected.", ErrorCodes.MediaNotReady);

        if (await db.UserVerifications.AnyAsync(v => v.UserId == userId && v.Type == dto.Type
                                                     && (v.Status == VerificationStatus.Pending || v.Status == VerificationStatus.UnderReview), ct))
            throw new ConflictException("A verification of this type is already being reviewed.");

        var now = Now;
        var v = new UserVerifications
        {
            UserId = userId, Type = dto.Type, Status = VerificationStatus.Pending, EvidenceMediaFileId = dto.EvidenceMediaId,
            UserNotes = dto.Notes, Provider = "manual", SubmittedAt = now
        };
        db.UserVerifications.Add(v);
        audit.Add(userId, "verification.submitted", "UserVerifications", v.Id.ToString(), new { dto.Type });
        await db.SaveChangesAsync(ct);
        return ToDto(v);
    }

    public async Task<IReadOnlyList<VerificationDto>> ListMineAsync(Guid userId, CancellationToken ct)
    {
        var now = Now;
        return await db.UserVerifications.AsNoTracking().Where(v => v.UserId == userId)
            .OrderByDescending(v => v.SubmittedAt)
            .Select(v => new VerificationDto(v.Id, v.Type,
                v.Status == VerificationStatus.Approved && v.ExpiresAt != null && v.ExpiresAt < now ? VerificationStatus.Expired : v.Status,
                v.SubmittedAt, v.ReviewedAt, v.RejectionReason, v.ExpiresAt))
            .ToListAsync(ct);
    }

    public async Task StartPhoneAsync(Guid userId, string phoneNumber, CancellationToken ct)
    {
        if (!sms.IsConfigured)
            throw new ServiceUnavailableException("Phone verification is not available on this server.", ErrorCodes.ProviderNotConfigured);
        var user = await userManager.FindByIdAsync(userId.ToString()) ?? throw new UnauthorizedException();
        var code = await userManager.GenerateChangePhoneNumberTokenAsync(user, phoneNumber);
        await sms.SendAsync(phoneNumber, $"Your Ratispar verification code is {code}. It expires in a few minutes.", ct);
        await audit.WriteAsync(userId, "verification.phone_code_sent", ct: ct);
    }

    public async Task<VerificationDto> ConfirmPhoneAsync(Guid userId, ConfirmPhoneVerificationDto dto, CancellationToken ct)
    {
        var user = await userManager.FindByIdAsync(userId.ToString()) ?? throw new UnauthorizedException();
        var result = await userManager.ChangePhoneNumberAsync(user, dto.PhoneNumber, dto.Code);
        if (!result.Succeeded) throw new RequestValidationException("code", "The code is invalid or has expired.");

        var now = Now;
        var v = new UserVerifications
        {
            UserId = userId, Type = VerificationType.Phone, Status = VerificationStatus.Approved, Provider = "sms", SubmittedAt = now, ReviewedAt = now
        };
        db.UserVerifications.Add(v);
        audit.Add(userId, "verification.phone_verified", "Users", userId.ToString());
        await db.SaveChangesAsync(ct);
        return ToDto(v);
    }

    public async Task MarkUnderReviewAsync(Guid moderatorId, Guid verificationId, CancellationToken ct)
    {
        var updated = await db.UserVerifications.Where(v => v.Id == verificationId && v.Status == VerificationStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.Status, VerificationStatus.UnderReview).SetProperty(v => v.ReviewedById, moderatorId), ct);
        if (updated == 0) throw new ConflictException("The verification is not pending.");
    }

    public async Task<VerificationDto> ReviewAsync(Guid moderatorId, Guid verificationId, bool approve, string? reason, CancellationToken ct)
    {
        var v = await db.UserVerifications.Include(x => x.User).FirstOrDefaultAsync(x => x.Id == verificationId, ct)
                ?? throw new NotFoundException("Verification not found.");
        if (v.Status is not (VerificationStatus.Pending or VerificationStatus.UnderReview))
            throw new ConflictException("This verification has already been decided.");
        if (!approve && string.IsNullOrWhiteSpace(reason)) throw new RequestValidationException("reason", "A reason is required when rejecting.");

        var now = Now;
        v.Status = approve ? VerificationStatus.Approved : VerificationStatus.Rejected;
        v.ReviewedById = moderatorId;
        v.ReviewedAt = now;
        v.RejectionReason = approve ? null : reason;
        if (approve)
        {
            switch (v.Type)
            {
                case VerificationType.Selfie or VerificationType.ProfilePhoto:
                    v.User.IsPhotoVerified = true;
                    break;
                case VerificationType.Age:
                    v.User.IsAgeVerified = true;
                    if (v.User.AgeVerificationRequired)
                    {
                        v.User.AgeVerificationRequired = false;
                        v.User.ProfileVisibility = ProfileVisibility.Visible;
                    }
                    break;
                case VerificationType.Identity:
                    v.User.IsIdentityVerified = true;
                    v.User.IsAgeVerified = true;
                    v.ExpiresAt = now.AddDays(options.Value.IdentityVerificationValidDays);
                    break;
            }
        }

        if (v.EvidenceMediaFileId is { } evidence)
            await db.MediaFiles.Where(m => m.Id == evidence && m.Status == MediaStatus.PendingModeration)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, MediaStatus.Ready), ct);

        db.ModerationActions.Add(new ModerationActions
        {
            TargetUserId = v.UserId, ModeratorId = moderatorId, VerificationId = v.Id,
            ActionType = approve ? ModerationActionType.VerificationApproved : ModerationActionType.VerificationRejected,
            Reason = reason ?? "Approved", CreatedAt = now
        });
        audit.Add(moderatorId, approve ? "verification.approved" : "verification.rejected", "UserVerifications", v.Id.ToString(), new { v.Type });
        await db.SaveChangesAsync(ct);

        await notifications.NotifyAsync(new NotificationRequest(v.UserId, NotificationType.ProfileVerification,
            approve ? "Verification approved" : "Verification not approved",
            approve ? $"Your {v.Type} verification was approved." : $"Your {v.Type} verification was not approved: {reason}",
            new Dictionary<string, string> { ["verificationId"] = v.Id.ToString() }, DeduplicationKey: $"verification:{v.Id:N}"), ct);
        return ToDto(v);
    }

    private static VerificationDto ToDto(UserVerifications v) =>
        new(v.Id, v.Type, v.Status, v.SubmittedAt, v.ReviewedAt, v.RejectionReason, v.ExpiresAt);
}
