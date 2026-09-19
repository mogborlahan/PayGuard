using Microsoft.EntityFrameworkCore;
using PayGuard.Admin.Domain;

namespace PayGuard.Admin.Infrastructure;

public class AdminDbContext : DbContext
{
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<SystemConfiguration> SystemConfigurations => Set<SystemConfiguration>();
    public DbSet<ApprovalRequest> ApprovalRequests => Set<ApprovalRequest>();
    public DbSet<SystemConfigurationHistory> ConfigurationHistory => Set<SystemConfigurationHistory>();
    public DbSet<BreakGlassAccess> BreakGlassAccesses => Set<BreakGlassAccess>();
    public DbSet<ErrorEvent> ErrorEvents => Set<ErrorEvent>();
    public DbSet<ImmutableAuditOutbox> ImmutableAuditOutbox => Set<ImmutableAuditOutbox>();
    public DbSet<ImmutableAuditWorkerHeartbeat> ImmutableAuditWorkerHeartbeats => Set<ImmutableAuditWorkerHeartbeat>();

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
            entity.Property(l => l.ActorType).HasMaxLength(10).IsRequired().HasDefaultValue("Admin");
            entity.HasIndex(l => l.AdminId);
            entity.HasIndex(l => l.Action);
            entity.HasIndex(l => l.CreatedAt);
            entity.HasIndex(l => l.ActorType);
            // §27.12/T-2: operator actions performed on behalf of a user are filterable
            // by the subject without scanning the whole append-only trail.
            entity.HasIndex(l => l.OnBehalfOfUserId);
        });

        builder.Entity<SystemConfiguration>(entity =>
        {
            entity.ToTable("system_configurations");

            entity.HasKey(c => c.Id);
            entity.Property(c => c.Key).HasMaxLength(100).IsRequired();
            entity.HasIndex(c => c.Key).IsUnique();
            entity.Property(c => c.Value).HasMaxLength(2000).IsRequired();
            entity.Property(c => c.Description).HasMaxLength(500);
            entity.Property(c => c.Tier).HasConversion<int>().IsRequired().HasDefaultValue(ConfigTier.Standard);
            entity.Property(c => c.ValueType).HasConversion<int>().IsRequired().HasDefaultValue(ConfigValueType.String);
            entity.Property(c => c.IsSecret).IsRequired().HasDefaultValue(false);
            entity.Property(c => c.Version).IsRequired().HasDefaultValue(1);
            entity.Property(c => c.Category).HasConversion<int>().IsRequired().HasDefaultValue(ConfigCategory.Money);
            entity.HasIndex(c => c.Tier);
            entity.HasIndex(c => c.Category);
        });

        builder.Entity<SystemConfigurationHistory>(entity =>
        {
            entity.ToTable("system_configuration_history");

            entity.HasKey(h => h.Id);
            entity.Property(h => h.Key).HasMaxLength(100).IsRequired();
            entity.Property(h => h.OldValueMasked).HasMaxLength(2000);
            entity.Property(h => h.NewValueMasked).HasMaxLength(2000);
            entity.Property(h => h.Reason).HasMaxLength(1000).IsRequired();
            entity.Property(h => h.Action).HasMaxLength(50).IsRequired();
            entity.Property(h => h.ApprovalStatus).HasConversion<int>().IsRequired().HasDefaultValue(ConfigChangeApprovalStatus.NotRequired);
            entity.HasIndex(h => h.Key);
            entity.HasIndex(h => h.ChangedAt);
            entity.HasIndex(h => h.ApprovalStatus);
        });

        builder.Entity<ApprovalRequest>(entity =>
        {
            entity.ToTable("approval_requests");

            entity.HasKey(a => a.Id);
            entity.Property(a => a.RequestType).HasConversion<int>().IsRequired();
            entity.Property(a => a.Status).HasConversion<int>().IsRequired();
            entity.Property(a => a.Amount).HasPrecision(18, 2);
            entity.Property(a => a.Reason).HasMaxLength(500);
            entity.Property(a => a.RejectionReason).HasMaxLength(500);
            entity.Property(a => a.ConfigKey).HasMaxLength(200);
            entity.Property(a => a.ProposedValue).HasMaxLength(1000);
            entity.HasIndex(a => a.Status);
            entity.HasIndex(a => a.TransactionId);
            entity.HasIndex(a => a.RequestedBy);
        });

        builder.Entity<BreakGlassAccess>(entity =>
        {
            entity.ToTable("break_glass_access");

            entity.HasKey(b => b.Id);
            entity.Property(b => b.Reason).HasMaxLength(1000).IsRequired();
            entity.Property(b => b.Status).HasConversion<int>().IsRequired();
            entity.Property(b => b.Aspect).HasConversion<int>().IsRequired();
            entity.Property(b => b.RevocationReason).HasMaxLength(500);
            entity.HasIndex(b => b.Status);
            entity.HasIndex(b => b.RequestedBy);
            entity.HasIndex(b => b.ExpiresAt);
        });

        builder.Entity<ImmutableAuditOutbox>(entity =>
        {
            entity.ToTable("immutable_audit_outbox");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Action).HasMaxLength(100).IsRequired();
            entity.Property(e => e.EntityType).HasMaxLength(50).IsRequired();
            entity.Property(e => e.EntityId).HasMaxLength(100).IsRequired();
            entity.Property(e => e.Details).HasMaxLength(2000);
            entity.Property(e => e.LastError).HasMaxLength(2000);
            entity.HasIndex(e => new { e.DeliveredAtUtc, e.NextAttemptAtUtc });
            entity.HasIndex(e => e.AuditLogId).IsUnique();
        });

        builder.Entity<ImmutableAuditWorkerHeartbeat>(entity =>
        {
            entity.ToTable("immutable_audit_worker_heartbeat");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.LastError).HasMaxLength(2000);
        });

        builder.Entity<ErrorEvent>(entity =>
        {
            entity.ToTable("error_events");

            entity.HasKey(e => e.Id);
            entity.Property(e => e.Message).HasMaxLength(2000).IsRequired();
            entity.Property(e => e.ExceptionType).HasMaxLength(200);
            entity.Property(e => e.CorrelationId).HasMaxLength(64);
            entity.Property(e => e.Source).HasConversion<int>().IsRequired();
            entity.Property(e => e.Category).HasConversion<int>().IsRequired();
            entity.Property(e => e.Severity).HasConversion<int>().IsRequired();
            entity.Property(e => e.Metadata).HasMaxLength(4000);
            entity.HasIndex(e => e.Source);
            entity.HasIndex(e => e.Category);
            entity.HasIndex(e => e.Severity);
            entity.HasIndex(e => e.CreatedAt);
            entity.HasIndex(e => e.IsResolved);
            entity.HasIndex(e => e.CorrelationId);
        });
    }
}
