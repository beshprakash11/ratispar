using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Infrastructure.Persistence.Configurations;

public sealed class UsersConfiguration : IEntityTypeConfiguration<Users>
{
    public void Configure(EntityTypeBuilder<Users> b)
    {
        b.Property(x => x.UserName).HasMaxLength(30);
        b.Property(x => x.NormalizedUserName).HasMaxLength(30);
        b.Property(x => x.Email).HasMaxLength(256);
        b.Property(x => x.NormalizedEmail).HasMaxLength(256);
        b.HasIndex(x => x.NormalizedEmail).IsUnique().HasDatabaseName("UX_Users_NormalizedEmail");
        b.Property(x => x.PhoneNumber).HasMaxLength(32);
        b.Property(x => x.DisplayName).HasMaxLength(50).IsRequired();
        b.Property(x => x.FirstName).HasMaxLength(50).IsRequired();
        b.Property(x => x.LastName).HasMaxLength(50);
        b.Property(x => x.Bio).HasMaxLength(1000);
        b.Property(x => x.Occupation).HasMaxLength(100);
        b.Property(x => x.Education).HasMaxLength(100);

        // Discovery candidate filter.
        b.HasIndex(x => new { x.AccountStatus, x.ProfileVisibility, x.Gender, x.DateOfBirth })
            .HasDatabaseName("IX_Users_Discovery");
        b.HasIndex(x => x.LastActiveAt);
        b.HasIndex(x => x.CreatedAt);

        b.HasOne(x => x.Preferences).WithOne(x => x.User).HasForeignKey<UserPreferences>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Settings).WithOne(x => x.User).HasForeignKey<UserSettings>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Location).WithOne(x => x.User).HasForeignKey<UserLocations>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.NotificationPreferences).WithOne(x => x.User).HasForeignKey<NotificationPreferences>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class RolesConfiguration : IEntityTypeConfiguration<Roles>
{
    public void Configure(EntityTypeBuilder<Roles> b) => b.Property(x => x.Description).HasMaxLength(200);
}

public sealed class UserSessionsConfiguration : IEntityTypeConfiguration<UserSessions>
{
    public void Configure(EntityTypeBuilder<UserSessions> b)
    {
        b.Property(x => x.DeviceName).HasMaxLength(100);
        b.Property(x => x.IpAddress).HasMaxLength(45);
        b.Property(x => x.UserAgent).HasMaxLength(512);
        b.Property(x => x.RevokedReason).HasMaxLength(100);
        b.HasIndex(x => new { x.UserId, x.RevokedAt });
        b.HasIndex(x => x.ExpiresAt);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Device).WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class RefreshTokensConfiguration : IEntityTypeConfiguration<RefreshTokens>
{
    public void Configure(EntityTypeBuilder<RefreshTokens> b)
    {
        b.Property(x => x.TokenHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.Property(x => x.RevokedReason).HasMaxLength(100);
        b.HasIndex(x => x.ExpiresAt);
        b.HasOne(x => x.Session).WithMany(x => x.RefreshTokens).HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class UserDevicesConfiguration : IEntityTypeConfiguration<UserDevices>
{
    public void Configure(EntityTypeBuilder<UserDevices> b)
    {
        b.Property(x => x.DeviceIdentifier).HasMaxLength(128).IsRequired();
        b.Property(x => x.PushToken).HasMaxLength(512);
        b.Property(x => x.DeviceName).HasMaxLength(100);
        b.Property(x => x.AppVersion).HasMaxLength(32);
        b.HasIndex(x => new { x.UserId, x.DeviceIdentifier }).IsUnique();
        b.HasIndex(x => x.PushToken).IsUnique();
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class UserSettingsConfiguration : IEntityTypeConfiguration<UserSettings>
{
    public void Configure(EntityTypeBuilder<UserSettings> b)
    {
        b.Property(x => x.Language).HasMaxLength(10);
        b.HasIndex(x => x.UserId).IsUnique();
    }
}

public sealed class UserVerificationsConfiguration : IEntityTypeConfiguration<UserVerifications>
{
    public void Configure(EntityTypeBuilder<UserVerifications> b)
    {
        b.Property(x => x.Provider).HasMaxLength(50);
        b.Property(x => x.ProviderReference).HasMaxLength(200);
        b.Property(x => x.UserNotes).HasMaxLength(500);
        b.Property(x => x.RejectionReason).HasMaxLength(500);
        b.HasIndex(x => new { x.UserId, x.Type });
        b.HasIndex(x => new { x.Status, x.SubmittedAt });
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.EvidenceMediaFile).WithMany().HasForeignKey(x => x.EvidenceMediaFileId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class UserConsentsConfiguration : IEntityTypeConfiguration<UserConsents>
{
    public void Configure(EntityTypeBuilder<UserConsents> b)
    {
        b.Property(x => x.Version).HasMaxLength(20).IsRequired();
        b.Property(x => x.IpAddress).HasMaxLength(45);
        b.Property(x => x.UserAgent).HasMaxLength(512);
        b.HasIndex(x => new { x.UserId, x.ConsentType, x.RecordedAt });
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class UserLoginHistoryConfiguration : IEntityTypeConfiguration<UserLoginHistory>
{
    public void Configure(EntityTypeBuilder<UserLoginHistory> b)
    {
        b.Property(x => x.FailureReason).HasMaxLength(50);
        b.Property(x => x.IpAddress).HasMaxLength(45);
        b.Property(x => x.UserAgent).HasMaxLength(512);
        b.HasIndex(x => new { x.UserId, x.CreatedAt });
        b.HasIndex(x => x.CreatedAt);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class AccountDeletionRequestsConfiguration : IEntityTypeConfiguration<AccountDeletionRequests>
{
    public void Configure(EntityTypeBuilder<AccountDeletionRequests> b)
    {
        b.Property(x => x.Reason).HasMaxLength(500);
        b.HasIndex(x => new { x.Status, x.ScheduledFor });
        b.HasIndex(x => x.UserId);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class DataExportRequestsConfiguration : IEntityTypeConfiguration<DataExportRequests>
{
    public void Configure(EntityTypeBuilder<DataExportRequests> b)
    {
        b.Property(x => x.StorageKey).HasMaxLength(400);
        b.Property(x => x.Error).HasMaxLength(1000);
        b.HasIndex(x => new { x.UserId, x.RequestedAt });
        b.HasIndex(x => new { x.Status, x.ExpiresAt });
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
