using Microsoft.EntityFrameworkCore;
using PayGuard.Admin.Domain;

namespace PayGuard.Admin.Infrastructure;

public class AdminDbContext : DbContext
{
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<SystemConfiguration> SystemConfigurations => Set<SystemConfiguration>();

    public AdminDbContext(DbContextOptions<AdminDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema("admin");

        builder.Entity<AuditLog>(entity =>
        {
            entity.ToTable("audit_logs");

            entity.HasKey(l => l.Id);
            entity.Property(l => l.Action).HasMaxLength(100).IsRequired();
            entity.Property(l => l.EntityType).HasMaxLength(50).IsRequired();
            entity.Property(l => l.EntityId).HasMaxLength(100).IsRequired();
            entity.HasIndex(l => l.AdminId);
            entity.HasIndex(l => l.Action);
            entity.HasIndex(l => l.CreatedAt);
        });

        builder.Entity<SystemConfiguration>(entity =>
        {
            entity.ToTable("system_configurations");

            entity.HasKey(c => c.Id);
            entity.Property(c => c.Key).HasMaxLength(100).IsRequired();
            entity.HasIndex(c => c.Key).IsUnique();
            entity.Property(c => c.Value).HasMaxLength(500).IsRequired();
            entity.Property(c => c.Description).HasMaxLength(500);
        });
    }
}
