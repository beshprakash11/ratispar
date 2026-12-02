using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Infrastructure.Persistence.Configurations;

public sealed class ReportsConfiguration : IEntityTypeConfiguration<Reports>
{
    public void Configure(EntityTypeBuilder<Reports> b)
    {
        b.Property(x => x.Description).HasMaxLength(2000);
        b.Property(x => x.ResolutionNotes).HasMaxLength(2000);
        b.HasIndex(x => new { x.Status, x.CreatedAt }).HasDatabaseName("IX_Reports_Queue");
        b.HasIndex(x => x.ReportedUserId);
        b.HasIndex(x => new { x.ReporterId, x.CreatedAt });
        b.HasOne(x => x.Reporter).WithMany().HasForeignKey(x => x.ReporterId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne(x => x.ReportedUser).WithMany().HasForeignKey(x => x.ReportedUserId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<Messages>().WithMany().HasForeignKey(x => x.MessageId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<MediaFiles>().WithMany().HasForeignKey(x => x.MediaFileId).OnDelete(DeleteBehavior.NoAction);
        b.HasMany(x => x.Evidence).WithOne(x => x.Report).HasForeignKey(x => x.ReportId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class ReportEvidenceConfiguration : IEntityTypeConfiguration<ReportEvidence>
{
    public void Configure(EntityTypeBuilder<ReportEvidence> b)
    {
        b.Property(x => x.SnapshotText).HasMaxLength(4000);
        b.HasIndex(x => x.RetainUntil);
        b.HasOne<MediaFiles>().WithMany().HasForeignKey(x => x.MediaFileId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class ModerationActionsConfiguration : IEntityTypeConfiguration<ModerationActions>
{
    public void Configure(EntityTypeBuilder<ModerationActions> b)
    {
        b.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        b.HasIndex(x => new { x.TargetUserId, x.CreatedAt });
        b.HasIndex(x => new { x.ModeratorId, x.CreatedAt });
        b.HasOne<Users>().WithMany().HasForeignKey(x => x.TargetUserId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<Users>().WithMany().HasForeignKey(x => x.ModeratorId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<Reports>().WithMany().HasForeignKey(x => x.ReportId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class ModerationAppealsConfiguration : IEntityTypeConfiguration<ModerationAppeals>
{
    public void Configure(EntityTypeBuilder<ModerationAppeals> b)
    {
        b.Property(x => x.Message).HasMaxLength(2000).IsRequired();
        b.Property(x => x.ResponseNotes).HasMaxLength(2000);
        b.HasIndex(x => new { x.Status, x.CreatedAt });
        b.HasIndex(x => x.ModerationActionId).IsUnique();
        b.HasOne(x => x.ModerationAction).WithMany().HasForeignKey(x => x.ModerationActionId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Users>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class UserBansConfiguration : IEntityTypeConfiguration<UserBans>
{
    public void Configure(EntityTypeBuilder<UserBans> b)
    {
        b.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
        b.HasIndex(x => new { x.UserId, x.LiftedAt });
        b.HasIndex(x => x.ExpiresAt);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class AuditLogsConfiguration : IEntityTypeConfiguration<AuditLogs>
{
    public void Configure(EntityTypeBuilder<AuditLogs> b)
    {
        b.Property(x => x.Action).HasMaxLength(100).IsUnicode(false).IsRequired();
        b.Property(x => x.EntityType).HasMaxLength(100).IsUnicode(false);
        b.Property(x => x.EntityId).HasMaxLength(100).IsUnicode(false);
        b.Property(x => x.DetailsJson).HasMaxLength(4000);
        b.Property(x => x.IpAddress).HasMaxLength(45);
        b.Property(x => x.CorrelationId).HasMaxLength(64);
        b.HasIndex(x => x.CreatedAt);
        b.HasIndex(x => new { x.ActorUserId, x.CreatedAt });
        b.HasIndex(x => new { x.Action, x.CreatedAt });
    }
}
