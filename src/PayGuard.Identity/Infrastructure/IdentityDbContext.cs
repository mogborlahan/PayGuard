using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using PayGuard.Identity.Domain;
using PayGuard.Shared.Enums;

namespace PayGuard.Identity.Infrastructure;

public class IdentityDbContext : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>
{
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<SessionEventLog> SessionEventLogs => Set<SessionEventLog>();
    public DbSet<TrustScoreSnapshot> TrustScoreSnapshots => Set<TrustScoreSnapshot>();
    public DbSet<TrustScoreEventLedger> TrustScoreEventLedgers => Set<TrustScoreEventLedger>();
    public DbSet<ScoringConfigVersion> ScoringConfigVersions => Set<ScoringConfigVersion>();
    public DbSet<ScoreAppeal> ScoreAppeals => Set<ScoreAppeal>();
    public DbSet<RefreshTokenUsageLog> RefreshTokenUsageLogs => Set<RefreshTokenUsageLog>();
    public DbSet<ConsentAcceptance> ConsentAcceptances => Set<ConsentAcceptance>();
    public DbSet<Delegation> Delegations => Set<Delegation>();

    public IdentityDbContext(DbContextOptions<IdentityDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.HasDefaultSchema("identity");

        builder.Entity<ApplicationUser>(entity =>
        {
            entity.Property(u => u.FirstName).HasMaxLength(100).IsRequired();
            entity.Property(u => u.LastName).HasMaxLength(100).IsRequired();
            entity.Property(u => u.KYCStatus).HasConversion<int>();
            entity.Property(u => u.TrustScore).HasPrecision(5, 2);
            entity.Property(u => u.UserType).HasConversion<int>().HasDefaultValue(UserType.App);
            entity.HasIndex(u => u.UserType);

            // Escrow identity (single identity per user — buyer/seller is a transaction role,
            // not a second escrow identity). Stable public identifier, never a secret.
            entity.Property(u => u.EscrowIdentityId).HasMaxLength(9);
            entity.HasIndex(u => u.EscrowIdentityId).IsUnique().HasFilter("\"EscrowIdentityId\" IS NOT NULL");

            // Credential rotation counter — invalidates stale authorizations/links when incremented.
            entity.Property(u => u.CredentialVersion).HasDefaultValue(1);

            // Deterministic HMAC-SHA256 of the normalized NIN. Raw NINs are never stored.
            entity.Property(u => u.NinHash).HasMaxLength(64);
            entity.HasIndex(u => u.NinHash).IsUnique().HasFilter("\"NinHash\" IS NOT NULL");

            // Buyer-specific trust score (0-40 max)
            entity.Property(u => u.BuyerTrustScore).HasPrecision(5, 2);
            entity.Property(u => u.AcceptedContractVersion).HasMaxLength(20);
        });

        builder.Entity<UserSession>(entity =>
        {
            entity.ToTable("user_sessions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Status).HasMaxLength(30).IsRequired();
            entity.Property(e => e.ActiveRole).HasMaxLength(30);
            entity.Property(e => e.DeviceLabel).HasMaxLength(200);
            entity.Property(e => e.IpAddress).HasMaxLength(50);
            entity.Property(e => e.UserAgent).HasMaxLength(500);
            entity.Property(e => e.RevokedBy).HasMaxLength(50);
            entity.Property(e => e.RevocationReason).HasMaxLength(500);
            entity.Property(e => e.RefreshTokenFamilyId).HasMaxLength(64);
            entity.Property(e => e.RefreshTokenHash).HasMaxLength(128);
            entity.Property(e => e.CurrentJti).HasMaxLength(64);
            entity.Property(e => e.CurrentJtiLegacy);
            entity.Property(e => e.DeviceFingerprintHash).HasMaxLength(64);
            entity.HasIndex(e => e.DeviceFingerprintHash)
                .HasDatabaseName("IX_user_sessions_device_fingerprint")
                .HasFilter("\"DeviceFingerprintHash\" IS NOT NULL");

            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            // Partial unique index: only one ACTIVE session per user
            entity.HasIndex(e => e.UserId)
                .IsUnique()
                .HasDatabaseName("IX_user_sessions_user_id_active")
                .HasFilter("\"Status\" = 'Active'");

            entity.HasIndex(e => e.Status);
        });

        builder.Entity<SessionEventLog>(entity =>
        {
            entity.ToTable("session_event_logs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.EventType).HasMaxLength(40).IsRequired();
            entity.Property(e => e.Metadata).HasMaxLength(2000);
            entity.HasIndex(e => e.SessionId);
            entity.HasIndex(e => e.UserId);
            entity.HasIndex(e => e.CreatedAt);
        });

        builder.Entity<TrustScoreSnapshot>(entity =>
        {
            entity.ToTable("trust_score_snapshots", "scoring");
            entity.HasKey(e => e.UserId);
            entity.Property(e => e.StandingScore).IsRequired();
            entity.Property(e => e.StandingTier).HasConversion<int>().IsRequired();
            entity.Property(e => e.DisplayedStandingTier).HasConversion<int>().IsRequired();
            entity.Property(e => e.ExperienceLevel).HasConversion<int>().IsRequired();
            entity.Property(e => e.Trend).HasConversion<int>().IsRequired();
            entity.HasOne(e => e.User)
                .WithOne()
                .HasForeignKey<TrustScoreSnapshot>(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<TrustScoreEventLedger>(entity =>
        {
            entity.ToTable("trust_score_event_ledger", "scoring");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.EventType).HasConversion<int>().IsRequired();
            entity.Property(e => e.RawScoreDelta).HasPrecision(8, 2);
            entity.Property(e => e.AppliedScoreDelta).HasPrecision(8, 2);
            entity.Property(e => e.DisputeSeverity).HasConversion<int?>();
            entity.Property(e => e.ReasonText).HasMaxLength(500).IsRequired();
            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(e => e.UserId);
            entity.HasIndex(e => e.CreatedAt);
            entity.HasIndex(e => e.EventType);
        });

        builder.Entity<ScoringConfigVersion>(entity =>
        {
            entity.ToTable("scoring_config_versions", "scoring");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.VersionLabel).HasMaxLength(100).IsRequired();
            entity.HasIndex(e => e.VersionLabel).IsUnique();
            entity.HasIndex(e => e.EffectiveFrom);
        });

        builder.Entity<ConsentAcceptance>(entity =>
        {
            entity.ToTable("consent_acceptances", "identity");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.ContractVersion).HasMaxLength(20).IsRequired();
            entity.Property(e => e.IpAddress).HasMaxLength(50);
            entity.Property(e => e.UserAgent).HasMaxLength(500);
            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(e => e.UserId);
            entity.HasIndex(e => e.ContractVersion);
            entity.HasIndex(e => e.AcceptedAtUtc);
        });

        builder.Entity<RefreshTokenUsageLog>(entity =>
        {
            entity.ToTable("refresh_token_usage_log", "identity");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TokenFamilyId).HasMaxLength(64).IsRequired();
            entity.Property(e => e.Jti).HasMaxLength(64);
            entity.Property(e => e.IpAddress).HasMaxLength(50);
            entity.HasIndex(e => e.SessionId);
            entity.HasIndex(e => e.TokenFamilyId);
            entity.HasIndex(e => e.UsedAt);
        });

        builder.Entity<Delegation>(entity =>
        {
            entity.ToTable("delegations");

            entity.HasKey(d => d.Id);

            entity.Property(d => d.Purpose).HasMaxLength(500).IsRequired();
            entity.Property(d => d.Scope).HasConversion<int>().IsRequired();
            entity.Property(d => d.Status).HasConversion<int>().IsRequired();
            entity.Property(d => d.AuthorizationVersion).IsRequired().HasDefaultValue(1);

            // Primary query path: "active delegations granted BY a user" (§16 cap,
            // delegation-management screens) and "TO a user" (§18 validation chain).
            entity.HasIndex(d => new { d.DelegatorUserId, d.Status });
            entity.HasIndex(d => new { d.DelegateUserId, d.Status });

            // Cascade-revocation path: find every delegation derived from a parent (§15).
            entity.HasIndex(d => d.ParentDelegationId)
                .HasFilter("\"ParentDelegationId\" IS NOT NULL");

            entity.HasIndex(d => d.ExpiresAt);
        });

        builder.Entity<ScoreAppeal>(entity =>
        {
            entity.ToTable("score_appeals", "scoring");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Status).HasConversion<int>().IsRequired();
            entity.Property(e => e.UserStatement).HasMaxLength(2000).IsRequired();
            entity.Property(e => e.AdminNotes).HasMaxLength(1000);
            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(e => e.RelatedEvent)
                .WithMany()
                .HasForeignKey(e => e.RelatedEventId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(e => e.UserId);
            entity.HasIndex(e => e.Status);
            entity.HasIndex(e => e.RelatedEventId);
        });
    }
}
