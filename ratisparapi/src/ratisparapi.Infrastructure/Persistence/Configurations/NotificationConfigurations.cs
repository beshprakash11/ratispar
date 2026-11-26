using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ratisparapi.Core.Models.Domain;

namespace ratisparapi.Infrastructure.Persistence.Configurations;

public sealed class NotificationsConfiguration : IEntityTypeConfiguration<Notifications>
{
    public void Configure(EntityTypeBuilder<Notifications> b)
    {
        b.Property(x => x.Title).HasMaxLength(150).IsRequired();
        b.Property(x => x.Message).HasMaxLength(500).IsRequired();
        b.Property(x => x.DataJson).HasMaxLength(2000);
        b.Property(x => x.DeduplicationKey).HasMaxLength(150);
        b.HasIndex(x => new { x.UserId, x.ReadStatus, x.CreatedAt }).HasDatabaseName("IX_Notifications_Unread");
        b.HasIndex(x => new { x.UserId, x.DeduplicationKey }).IsUnique().HasFilter("[DeduplicationKey] IS NOT NULL");
        b.HasQueryFilter(x => x.DeletedAt == null);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Deliveries).WithOne(x => x.Notification).HasForeignKey(x => x.NotificationId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class NotificationPreferencesConfiguration : IEntityTypeConfiguration<NotificationPreferences>
{
    public void Configure(EntityTypeBuilder<NotificationPreferences> b) => b.HasIndex(x => x.UserId).IsUnique();
}

public sealed class NotificationDeliveriesConfiguration : IEntityTypeConfiguration<NotificationDeliveries>
{
    public void Configure(EntityTypeBuilder<NotificationDeliveries> b)
    {
        b.Property(x => x.ProviderMessageId).HasMaxLength(200);
        b.Property(x => x.Error).HasMaxLength(1000);
        b.HasIndex(x => new { x.Status, x.LastAttemptAt });
        b.HasIndex(x => new { x.NotificationId, x.Channel, x.DeviceId }).IsUnique();
    }
}
