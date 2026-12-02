using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Infrastructure.Persistence.Configurations;

public sealed class SystemSettingsConfiguration : IEntityTypeConfiguration<SystemSettings>
{
    public void Configure(EntityTypeBuilder<SystemSettings> b)
    {
        b.Property(x => x.Key).HasMaxLength(100).IsUnicode(false).IsRequired();
        b.Property(x => x.Value).HasMaxLength(4000).IsRequired();
        b.Property(x => x.Description).HasMaxLength(500);
        b.HasIndex(x => x.Key).IsUnique();
    }
}

public sealed class FeatureFlagsConfiguration : IEntityTypeConfiguration<FeatureFlags>
{
    public void Configure(EntityTypeBuilder<FeatureFlags> b)
    {
        b.Property(x => x.Key).HasMaxLength(100).IsUnicode(false).IsRequired();
        b.Property(x => x.Description).HasMaxLength(500);
        b.HasIndex(x => x.Key).IsUnique();
    }
}

public sealed class OutboxMessagesConfiguration : IEntityTypeConfiguration<OutboxMessages>
{
    public void Configure(EntityTypeBuilder<OutboxMessages> b)
    {
        b.Property(x => x.Type).HasMaxLength(200).IsUnicode(false).IsRequired();
        b.Property(x => x.PayloadJson).IsRequired();
        b.Property(x => x.Error).HasMaxLength(2000);
        b.HasIndex(x => new { x.Status, x.NextAttemptAt }).HasDatabaseName("IX_Outbox_Pending");
        b.HasIndex(x => x.ProcessedAt);
    }
}

public sealed class IdempotencyRecordsConfiguration : IEntityTypeConfiguration<IdempotencyRecords>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecords> b)
    {
        b.Property(x => x.Key).HasMaxLength(100).IsRequired();
        b.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        b.HasIndex(x => new { x.UserId, x.Key }).IsUnique();
        b.HasIndex(x => x.ExpiresAt);
    }
}
