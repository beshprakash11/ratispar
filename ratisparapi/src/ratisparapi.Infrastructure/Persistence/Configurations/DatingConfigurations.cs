using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Infrastructure.Persistence.Configurations;

public sealed class LikesConfiguration : IEntityTypeConfiguration<Likes>
{
    public void Configure(EntityTypeBuilder<Likes> b)
    {
        b.HasIndex(x => new { x.SenderId, x.ReceiverId }).IsUnique();
        b.HasIndex(x => new { x.ReceiverId, x.Type, x.CreatedAt });
        b.HasIndex(x => new { x.SenderId, x.CreatedAt });
        b.ToTable(t => t.HasCheckConstraint("CK_Likes_NotSelf", "[SenderId] <> [ReceiverId]"));
        b.HasOne(x => x.Sender).WithMany().HasForeignKey(x => x.SenderId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne(x => x.Receiver).WithMany().HasForeignKey(x => x.ReceiverId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class MatchesConfiguration : IEntityTypeConfiguration<Matches>
{
    public void Configure(EntityTypeBuilder<Matches> b)
    {
        b.HasIndex(x => new { x.User1Id, x.User2Id }).IsUnique().HasDatabaseName("UX_Matches_Pair");
        b.HasIndex(x => new { x.User1Id, x.Status, x.MatchedAt });
        b.HasIndex(x => new { x.User2Id, x.Status, x.MatchedAt });
        b.ToTable(t => t.HasCheckConstraint("CK_Matches_NotSelf", "[User1Id] <> [User2Id]"));
        b.HasOne(x => x.User1).WithMany().HasForeignKey(x => x.User1Id).OnDelete(DeleteBehavior.NoAction);
        b.HasOne(x => x.User2).WithMany().HasForeignKey(x => x.User2Id).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class BlocksConfiguration : IEntityTypeConfiguration<Blocks>
{
    public void Configure(EntityTypeBuilder<Blocks> b)
    {
        b.HasIndex(x => new { x.BlockerId, x.BlockedUserId }).IsUnique();
        b.HasIndex(x => x.BlockedUserId);
        b.ToTable(t => t.HasCheckConstraint("CK_Blocks_NotSelf", "[BlockerId] <> [BlockedUserId]"));
        b.HasOne(x => x.Blocker).WithMany().HasForeignKey(x => x.BlockerId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne(x => x.BlockedUser).WithMany().HasForeignKey(x => x.BlockedUserId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class UserBoostsConfiguration : IEntityTypeConfiguration<UserBoosts>
{
    public void Configure(EntityTypeBuilder<UserBoosts> b)
    {
        b.HasIndex(x => new { x.UserId, x.EndsAt });
        b.HasIndex(x => x.EndsAt);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class MatchFeedbackConfiguration : IEntityTypeConfiguration<MatchFeedback>
{
    public void Configure(EntityTypeBuilder<MatchFeedback> b)
    {
        b.Property(x => x.Comment).HasMaxLength(500);
        b.HasIndex(x => new { x.MatchId, x.UserId }).IsUnique();
        b.ToTable(t => t.HasCheckConstraint("CK_MatchFeedback_Rating", "[Rating] BETWEEN 1 AND 5"));
        b.HasOne(x => x.Match).WithMany().HasForeignKey(x => x.MatchId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Users>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class UserDailyUsageConfiguration : IEntityTypeConfiguration<UserDailyUsage>
{
    public void Configure(EntityTypeBuilder<UserDailyUsage> b)
    {
        b.Property(x => x.FeatureKey).HasMaxLength(50).IsUnicode(false).IsRequired();
        b.HasIndex(x => new { x.UserId, x.UsageDate, x.FeatureKey }).IsUnique();
        b.HasIndex(x => x.UsageDate);
        b.HasOne<Users>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class UserEntitlementsConfiguration : IEntityTypeConfiguration<UserEntitlements>
{
    public void Configure(EntityTypeBuilder<UserEntitlements> b)
    {
        b.Property(x => x.FeatureKey).HasMaxLength(50).IsUnicode(false).IsRequired();
        b.Property(x => x.Notes).HasMaxLength(500);
        b.HasIndex(x => new { x.UserId, x.FeatureKey, x.EndsAt });
        b.HasIndex(x => x.SourceReferenceId);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
