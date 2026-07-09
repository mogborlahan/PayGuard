using Microsoft.EntityFrameworkCore;
using PayGuard.Notifications.Domain;
using PayGuard.Shared.Enums;

namespace PayGuard.Notifications.Infrastructure;

public class NotificationDbContext : DbContext
{
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationPreference> NotificationPreferences => Set<NotificationPreference>();
    public DbSet<DeviceToken> DeviceTokens => Set<DeviceToken>();

    public NotificationDbContext(DbContextOptions<NotificationDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema("notifications");

        builder.Entity<Notification>(entity =>
        {
            entity.ToTable("notifications");

            entity.HasKey(n => n.Id);
            entity.Property(n => n.Type).HasConversion<int>().IsRequired();
            entity.Property(n => n.Channel).HasMaxLength(20).IsRequired();
            entity.Property(n => n.Recipient).HasMaxLength(256).IsRequired();
            entity.Property(n => n.Subject).HasMaxLength(200).IsRequired();
            entity.Property(n => n.Body).HasMaxLength(5000).IsRequired();
            entity.Property(n => n.ErrorMessage).HasMaxLength(500);
            entity.HasIndex(n => n.UserId);
            entity.HasIndex(n => n.IsSent);
            entity.HasIndex(n => n.CreatedAt);
        });

        builder.Entity<NotificationPreference>(entity =>
        {
            entity.ToTable("notification_preferences");

            entity.HasKey(p => p.Id);
            entity.Property(p => p.EventType).HasMaxLength(100).IsRequired();
            entity.Property(p => p.Channel).HasMaxLength(20).IsRequired();
            entity.Property(p => p.IsEnabled).IsRequired();
            entity.HasIndex(p => p.UserId);
            entity.HasIndex(p => new { p.UserId, p.EventType, p.Channel }).IsUnique();
        });

        builder.Entity<DeviceToken>(entity =>
        {
            entity.ToTable("device_tokens");

            entity.HasKey(t => t.Id);
            entity.Property(t => t.Token).HasMaxLength(512).IsRequired();
            entity.Property(t => t.Platform).HasMaxLength(20).IsRequired();
            entity.HasIndex(t => t.UserId);
            entity.HasIndex(t => t.Token);
            entity.HasIndex(t => new { t.UserId, t.IsActive });
        });
    }
}
