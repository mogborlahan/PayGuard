using Microsoft.EntityFrameworkCore;
using PayGuard.Notifications.Domain;
using PayGuard.Shared.Enums;

namespace PayGuard.Notifications.Infrastructure;

public class NotificationDbContext : DbContext
{
    public DbSet<Notification> Notifications => Set<Notification>();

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
    }
}
