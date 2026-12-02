using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Infrastructure.Persistence.Configurations;

public sealed class SubscriptionPlansConfiguration : IEntityTypeConfiguration<SubscriptionPlans>
{
    public void Configure(EntityTypeBuilder<SubscriptionPlans> b)
    {
        b.Property(x => x.Code).HasMaxLength(50).IsUnicode(false).IsRequired();
        b.HasIndex(x => x.Code).IsUnique();
        b.Property(x => x.Name).HasMaxLength(100).IsRequired();
        b.Property(x => x.Description).HasMaxLength(500);
        b.Property(x => x.Currency).HasMaxLength(3).IsUnicode(false).IsRequired();
        b.Property(x => x.AppleProductId).HasMaxLength(200);
        b.Property(x => x.GoogleProductId).HasMaxLength(200);
        b.Property(x => x.StripePriceId).HasMaxLength(200);
        b.HasIndex(x => x.AppleProductId).IsUnique();
        b.HasIndex(x => x.GoogleProductId).IsUnique();
        b.HasIndex(x => x.StripePriceId).IsUnique();
        b.HasMany(x => x.Features).WithOne(x => x.Plan).HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class PlanFeaturesConfiguration : IEntityTypeConfiguration<PlanFeatures>
{
    public void Configure(EntityTypeBuilder<PlanFeatures> b)
    {
        b.Property(x => x.FeatureKey).HasMaxLength(50).IsUnicode(false).IsRequired();
        b.HasIndex(x => new { x.PlanId, x.FeatureKey }).IsUnique();
    }
}

public sealed class UserSubscriptionsConfiguration : IEntityTypeConfiguration<UserSubscriptions>
{
    public void Configure(EntityTypeBuilder<UserSubscriptions> b)
    {
        b.Property(x => x.ExternalSubscriptionId).HasMaxLength(200);
        b.Property(x => x.OriginalTransactionId).HasMaxLength(200);
        b.HasIndex(x => new { x.UserId, x.Status, x.CurrentPeriodEnd }).HasDatabaseName("IX_UserSubscriptions_Active");
        b.HasIndex(x => new { x.Status, x.CurrentPeriodEnd });
        b.HasIndex(x => new { x.Provider, x.ExternalSubscriptionId }).IsUnique().HasFilter("[ExternalSubscriptionId] IS NOT NULL");
        b.HasIndex(x => new { x.Provider, x.OriginalTransactionId });
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne(x => x.Plan).WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class PaymentsConfiguration : IEntityTypeConfiguration<Payments>
{
    public void Configure(EntityTypeBuilder<Payments> b)
    {
        b.Property(x => x.ExternalPaymentId).HasMaxLength(200).IsRequired();
        b.Property(x => x.Currency).HasMaxLength(3).IsUnicode(false).IsRequired();
        b.Property(x => x.Description).HasMaxLength(300);
        b.HasIndex(x => new { x.Provider, x.ExternalPaymentId }).IsUnique();
        b.HasIndex(x => new { x.UserId, x.CreatedAt });
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne(x => x.Subscription).WithMany().HasForeignKey(x => x.SubscriptionId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class PaymentWebhookEventsConfiguration : IEntityTypeConfiguration<PaymentWebhookEvents>
{
    public void Configure(EntityTypeBuilder<PaymentWebhookEvents> b)
    {
        b.Property(x => x.ExternalEventId).HasMaxLength(200).IsRequired();
        b.Property(x => x.EventType).HasMaxLength(100).IsRequired();
        b.Property(x => x.Error).HasMaxLength(2000);
        b.HasIndex(x => new { x.Provider, x.ExternalEventId }).IsUnique();
        b.HasIndex(x => new { x.Status, x.ReceivedAt });
    }
}
