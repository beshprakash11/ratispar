using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Infrastructure.Persistence.Configurations;

public sealed class MediaFilesConfiguration : IEntityTypeConfiguration<MediaFiles>
{
    public void Configure(EntityTypeBuilder<MediaFiles> b)
    {
        b.Property(x => x.StorageKey).HasMaxLength(400).IsRequired();
        b.HasIndex(x => x.StorageKey).IsUnique();
        b.Property(x => x.OriginalFileName).HasMaxLength(255);
        b.Property(x => x.ContentType).HasMaxLength(100).IsUnicode(false).IsRequired();
        b.Property(x => x.ChecksumSha256).HasMaxLength(64).IsUnicode(false);
        b.Property(x => x.RejectionReason).HasMaxLength(500);
        b.Property(x => x.ProcessingError).HasMaxLength(1000);
        b.HasIndex(x => new { x.Status, x.CreatedAt });
        b.HasIndex(x => new { x.OwnerId, x.Purpose, x.Status });
        b.HasQueryFilter(x => x.DeletedAt == null);
        b.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.NoAction);
        b.HasMany(x => x.Variants).WithOne(x => x.MediaFile).HasForeignKey(x => x.MediaFileId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class MediaUploadSessionsConfiguration : IEntityTypeConfiguration<MediaUploadSessions>
{
    public void Configure(EntityTypeBuilder<MediaUploadSessions> b)
    {
        b.Property(x => x.DeclaredContentType).HasMaxLength(100).IsUnicode(false).IsRequired();
        b.Property(x => x.DeclaredFileName).HasMaxLength(255);
        b.Property(x => x.TempStorageKey).HasMaxLength(400).IsRequired();
        b.Property(x => x.ReceivedChunks).HasMaxLength(4000).IsUnicode(false);
        b.HasIndex(x => new { x.Status, x.ExpiresAt });
        b.HasIndex(x => new { x.UserId, x.CreatedAt });
        b.HasOne<Users>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.MediaFile).WithMany().HasForeignKey(x => x.MediaFileId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class MediaVariantsConfiguration : IEntityTypeConfiguration<MediaVariants>
{
    public void Configure(EntityTypeBuilder<MediaVariants> b)
    {
        b.Property(x => x.StorageKey).HasMaxLength(400).IsRequired();
        b.HasIndex(x => x.StorageKey).IsUnique();
        b.Property(x => x.ContentType).HasMaxLength(100).IsUnicode(false).IsRequired();
        b.HasIndex(x => new { x.MediaFileId, x.VariantType }).IsUnique();
    }
}

public sealed class MediaModerationResultsConfiguration : IEntityTypeConfiguration<MediaModerationResults>
{
    public void Configure(EntityTypeBuilder<MediaModerationResults> b)
    {
        b.Property(x => x.Provider).HasMaxLength(50).IsRequired();
        b.Property(x => x.Notes).HasMaxLength(1000);
        b.HasIndex(x => new { x.MediaFileId, x.CreatedAt });
        b.HasOne(x => x.MediaFile).WithMany().HasForeignKey(x => x.MediaFileId).OnDelete(DeleteBehavior.Cascade);
    }
}
