using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Infrastructure.Persistence.Configurations;

public sealed class UserPreferencesConfiguration : IEntityTypeConfiguration<UserPreferences>
{
    public void Configure(EntityTypeBuilder<UserPreferences> b)
    {
        b.HasIndex(x => x.UserId).IsUnique();
        b.ToTable(t =>
        {
            t.HasCheckConstraint("CK_UserPreferences_Age", "[MinAge] >= 18 AND [MaxAge] >= [MinAge] AND [MaxAge] <= 120");
            t.HasCheckConstraint("CK_UserPreferences_Distance", "[MaxDistanceKm] BETWEEN 1 AND 20000");
        });
        b.HasMany(x => x.PreferredGenders).WithOne(x => x.UserPreferences).HasForeignKey(x => x.UserPreferencesId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class PreferredGendersConfiguration : IEntityTypeConfiguration<PreferredGenders>
{
    public void Configure(EntityTypeBuilder<PreferredGenders> b) => b.HasIndex(x => new { x.UserPreferencesId, x.Gender }).IsUnique();
}

public sealed class UserLocationsConfiguration : IEntityTypeConfiguration<UserLocations>
{
    public void Configure(EntityTypeBuilder<UserLocations> b)
    {
        // Spatial indexes cannot be declared through EF; see Persistence/Sql/PostMigration.sql (applied by DatabaseInitializer).
        b.Property(x => x.Point).HasColumnType("geography").IsRequired();
        b.Property(x => x.PublicPoint).HasColumnType("geography").IsRequired();
        b.Property(x => x.City).HasMaxLength(100);
        b.Property(x => x.Country).HasMaxLength(100);
        b.Property(x => x.CountryCode).HasMaxLength(2).IsUnicode(false);
        b.HasIndex(x => x.UserId).IsUnique();
        b.HasIndex(x => x.CountryCode);
    }
}

public sealed class InterestsConfiguration : IEntityTypeConfiguration<Interests>
{
    public void Configure(EntityTypeBuilder<Interests> b)
    {
        b.Property(x => x.Name).HasMaxLength(50).IsRequired();
        b.Property(x => x.Category).HasMaxLength(50);
        b.Property(x => x.Emoji).HasMaxLength(16);
        b.HasIndex(x => x.Name).IsUnique();
    }
}

public sealed class UsersInterestsConfiguration : IEntityTypeConfiguration<UsersInterests>
{
    public void Configure(EntityTypeBuilder<UsersInterests> b)
    {
        b.HasIndex(x => new { x.UserId, x.InterestId }).IsUnique();
        b.HasIndex(x => x.InterestId);
        b.HasOne(x => x.User).WithMany(x => x.Interests).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Interest).WithMany().HasForeignKey(x => x.InterestId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class LanguagesConfiguration : IEntityTypeConfiguration<Languages>
{
    public void Configure(EntityTypeBuilder<Languages> b)
    {
        b.Property(x => x.Code).HasMaxLength(10).IsUnicode(false).IsRequired();
        b.Property(x => x.Name).HasMaxLength(60).IsRequired();
        b.HasIndex(x => x.Code).IsUnique();
    }
}

public sealed class UserLanguagesConfiguration : IEntityTypeConfiguration<UserLanguages>
{
    public void Configure(EntityTypeBuilder<UserLanguages> b)
    {
        b.HasIndex(x => new { x.UserId, x.LanguageId }).IsUnique();
        b.HasOne(x => x.User).WithMany(x => x.Languages).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Language).WithMany().HasForeignKey(x => x.LanguageId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class ProfilePromptsConfiguration : IEntityTypeConfiguration<ProfilePrompts>
{
    public void Configure(EntityTypeBuilder<ProfilePrompts> b)
    {
        b.Property(x => x.Text).HasMaxLength(200).IsRequired();
        b.Property(x => x.Category).HasMaxLength(50);
        b.HasIndex(x => x.Text).IsUnique();
    }
}

public sealed class UserPromptAnswersConfiguration : IEntityTypeConfiguration<UserPromptAnswers>
{
    public void Configure(EntityTypeBuilder<UserPromptAnswers> b)
    {
        b.Property(x => x.Answer).HasMaxLength(300).IsRequired();
        b.HasIndex(x => new { x.UserId, x.PromptId }).IsUnique();
        b.HasOne(x => x.User).WithMany(x => x.PromptAnswers).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Prompt).WithMany().HasForeignKey(x => x.PromptId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class ProfileMediaConfiguration : IEntityTypeConfiguration<ProfileMedia>
{
    public void Configure(EntityTypeBuilder<ProfileMedia> b)
    {
        b.HasIndex(x => x.MediaFileId).IsUnique();
        b.HasIndex(x => new { x.UserId, x.Purpose, x.SortOrder });
        // At most one primary photo per user.
        b.HasIndex(x => x.UserId).IsUnique().HasFilter("[IsPrimary] = 1").HasDatabaseName("UX_ProfileMedia_Primary");
        b.HasOne(x => x.User).WithMany(x => x.ProfileMedia).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.MediaFile).WithMany().HasForeignKey(x => x.MediaFileId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class ProfileViewsConfiguration : IEntityTypeConfiguration<ProfileViews>
{
    public void Configure(EntityTypeBuilder<ProfileViews> b)
    {
        b.HasIndex(x => new { x.ViewedUserId, x.ViewedAt });
        b.HasIndex(x => new { x.ViewerId, x.ViewedUserId });
        b.HasOne<Users>().WithMany().HasForeignKey(x => x.ViewerId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<Users>().WithMany().HasForeignKey(x => x.ViewedUserId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class FavoritesConfiguration : IEntityTypeConfiguration<Favorites>
{
    public void Configure(EntityTypeBuilder<Favorites> b)
    {
        b.HasIndex(x => new { x.UserId, x.FavoriteUserId }).IsUnique();
        b.HasOne<Users>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<Users>().WithMany().HasForeignKey(x => x.FavoriteUserId).OnDelete(DeleteBehavior.NoAction);
    }
}
