using Microsoft.EntityFrameworkCore;
using PayGuard.Escrow.Domain;

namespace PayGuard.Escrow.Infrastructure;

public class EscrowDbContext : DbContext
{
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<TransactionEvent> TransactionEvents => Set<TransactionEvent>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<PendingPaymentOperation> PendingPaymentOperations => Set<PendingPaymentOperation>();
    public DbSet<QueuedDomainEvent> QueuedDomainEvents => Set<QueuedDomainEvent>();
    public DbSet<LedgerReconciliationAnomaly> LedgerReconciliationAnomalies => Set<LedgerReconciliationAnomaly>();
    public DbSet<BuyerReassignment> BuyerReassignments => Set<BuyerReassignment>();
    public DbSet<LinkAccessAttempt> LinkAccessAttempts => Set<LinkAccessAttempt>();
    public DbSet<DeliveryRecord> DeliveryRecords => Set<DeliveryRecord>();
    public DbSet<ReturnRecord> ReturnRecords => Set<ReturnRecord>();
    public DbSet<RiderReputation> RiderReputations => Set<RiderReputation>();
    public DbSet<IvrCallLog> IvrCallLogs => Set<IvrCallLog>();
    public DbSet<IvrRateLimitCounter> IvrRateLimitCounters => Set<IvrRateLimitCounter>();
    public DbSet<RuleDefinition> RuleDefinitions => Set<RuleDefinition>();
    public DbSet<SplitInstruction> SplitInstructions => Set<SplitInstruction>();
    public DbSet<TelephonyCostLog> TelephonyCostLogs => Set<TelephonyCostLog>();

    public EscrowDbContext(DbContextOptions<EscrowDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema("escrow");

        builder.Entity<Transaction>(entity =>
        {
            entity.ToTable("transactions");

            entity.HasKey(t => t.Id);
            entity.Property<uint>("xmin").IsRowVersion().HasColumnName("xmin");
            entity.Property(t => t.Reference).HasMaxLength(20).IsRequired();
            entity.HasIndex(t => t.Reference).IsUnique();
            entity.Property(t => t.Amount).HasPrecision(18, 2).IsRequired();
            entity.Property(t => t.DeliveryFee).HasPrecision(18, 2).IsRequired();
            entity.Property(t => t.EscrowAmount).HasPrecision(18, 2).IsRequired();
            entity.Property(t => t.Currency).HasMaxLength(3).IsRequired();
            entity.Property(t => t.Description).HasMaxLength(500).IsRequired();
            entity.Property(t => t.Status).HasConversion<int>().IsRequired();
            entity.Property(t => t.PayoutTransferRef).HasMaxLength(50);
            entity.Property(t => t.PayoutFailedReason).HasMaxLength(500);
            // Non-custodial escrow hold (§1, §4.3)
            entity.Property(t => t.PaymentProviderHoldId).HasMaxLength(100);
            entity.Property(t => t.BuyerAccountToken).HasMaxLength(200);
            entity.Property(t => t.SellerAccountToken).HasMaxLength(200);
            entity.HasIndex(t => t.BuyerId);
            entity.HasIndex(t => t.SellerId);
            entity.HasIndex(t => t.Status);

            // Buyer Lock (§2.3): LockedBuyerAccountId
            entity.Property(t => t.LockedBuyerAccountId);

            entity.HasMany(t => t.Events)
                  .WithOne()
                  .HasForeignKey(e => e.TransactionId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<TransactionEvent>(entity =>
        {
            entity.ToTable("transaction_events");

            entity.HasKey(e => e.Id);
            entity.Property(e => e.FromStatus).HasConversion<int>().IsRequired();
            entity.Property(e => e.ToStatus).HasConversion<int>().IsRequired();
            entity.Property(e => e.Reason).HasMaxLength(500);
            entity.Property(e => e.FraudLevel).HasMaxLength(20);
            entity.Property(e => e.FraudAction).HasMaxLength(40);
            entity.HasIndex(e => e.TransactionId);
        });

        builder.Entity<LedgerEntry>(entity =>
        {
            entity.ToTable("ledger_entries");

            entity.HasKey(e => e.Id);
            entity.Property(e => e.EntryType).HasConversion<int>().IsRequired();
            entity.Property(e => e.AmountKobo).IsRequired();
            entity.Property(e => e.BalanceKobo).IsRequired();
            entity.Property(e => e.ExternalReference).HasMaxLength(50);
            entity.Property(e => e.IdempotencyKey).HasMaxLength(64);
            entity.Property(e => e.Reason).HasMaxLength(500);
            entity.HasIndex(e => e.TransactionId);
            entity.HasIndex(e => e.EntryType);
            entity.HasIndex(e => e.CreatedAt);
            // De-dup guard for outbox executor writes (spec §3.2/§9). Postgres unique index
            // permits multiple NULL rows, so legacy entries without a key are unaffected.
            entity.HasIndex(e => e.IdempotencyKey).IsUnique();
        });

        builder.Entity<QueuedDomainEvent>(entity =>
        {
            entity.ToTable("queued_domain_events");

            entity.HasKey(e => e.EventId);
            entity.Property(e => e.RoutingKey).HasMaxLength(100).IsRequired();
            entity.Property(e => e.PayloadJson).HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.LastError).HasMaxLength(1000);
            entity.HasIndex(e => new { e.PublishedAt, e.AttemptCount, e.CreatedAt });
        });

        builder.Entity<PendingPaymentOperation>(entity =>
        {
            entity.ToTable("pending_payment_operations");

            entity.HasKey(o => o.Id);
            entity.Property(o => o.OpType).HasConversion<int>().IsRequired();
            entity.Property(o => o.PayloadJson).HasColumnType("jsonb").IsRequired();
            entity.Property(o => o.IdempotencyKey).HasMaxLength(64).IsRequired();
            entity.Property(o => o.Status).HasConversion<int>().IsRequired();
            entity.Property(o => o.ProviderReference).HasMaxLength(100);
            entity.Property(o => o.LastError).HasMaxLength(1000);
            entity.HasIndex(o => o.Status);
            entity.HasIndex(o => o.TransactionId);
            entity.HasIndex(o => o.IdempotencyKey).IsUnique();
        });

        builder.Entity<LedgerReconciliationAnomaly>(entity =>
        {
            entity.ToTable("ledger_reconciliation_anomalies");

            entity.HasKey(a => a.Id);
            entity.Property(a => a.AnomalyType).HasMaxLength(60).IsRequired();
            entity.Property(a => a.Details).HasColumnType("jsonb").IsRequired();
            entity.HasIndex(a => a.Resolved);
            entity.HasIndex(a => a.TransactionId);
            entity.HasIndex(a => a.DisputeId);
        });

        // ── Buyer Lock & Public ID Hardening (§7) ─────────────────────

        builder.Entity<BuyerReassignment>(entity =>
        {
            entity.ToTable("buyer_reassignments");

            entity.HasKey(e => e.Id);
            entity.Property(e => e.Reason).HasMaxLength(500);
            entity.HasIndex(e => e.TransactionId);
            entity.HasIndex(e => e.CreatedAt);
        });

        builder.Entity<SplitInstruction>(entity =>
        {
            entity.ToTable("split_instructions");

            entity.HasKey(s => s.Id);
            entity.Property(s => s.Percentage).HasPrecision(5, 2).IsRequired();
            entity.Property(s => s.Amount).HasPrecision(18, 2).IsRequired();
            entity.Property(s => s.Label).HasMaxLength(200);
            entity.Property(s => s.Status).HasMaxLength(30).IsRequired();
            entity.HasOne(s => s.Transaction)
                .WithMany()
                .HasForeignKey(s => s.TransactionId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(s => s.TransactionId);
            entity.HasIndex(s => s.Status);
        });

        builder.Entity<LinkAccessAttempt>(entity =>
        {
            entity.ToTable("link_access_attempts");

            entity.HasKey(e => e.Id);
            entity.Property(e => e.TokenHash).HasMaxLength(64).IsRequired();
            entity.Property(e => e.IpAddress).HasMaxLength(45);
            entity.Property(e => e.UserAgent).HasMaxLength(500);
            entity.Property(e => e.Result).HasConversion<int>().IsRequired();
            entity.HasIndex(e => e.TokenHash);
            entity.HasIndex(e => e.TransactionId);
            entity.HasIndex(e => e.AttemptedAccountId);
            entity.HasIndex(e => e.CreatedAt);
        });

        // ── Delivery / Return / Rider Tracking ──────────────────────

        builder.Entity<DeliveryRecord>(entity =>
        {
            entity.ToTable("delivery_records");

            entity.HasKey(e => e.Id);
            entity.Property(e => e.RiderOrBusName).HasMaxLength(200).IsRequired();
            entity.Property(e => e.RiderOrBusPhone).HasMaxLength(30).IsRequired();
            entity.Property(e => e.PickupStationName).HasMaxLength(200);
            entity.Property(e => e.PickupStationAddress).HasMaxLength(300);
            entity.Property(e => e.FormalCourierName).HasMaxLength(200);
            entity.Property(e => e.FormalCourierTrackingCode).HasMaxLength(100);
            entity.Property(e => e.FormalCourierDeliveryType).HasMaxLength(50);
            entity.Property(e => e.DeliveryPin).HasMaxLength(6).IsRequired();
            entity.Property(e => e.HandoffPhotoUrl).HasMaxLength(1000);
            entity.Property(e => e.BeforeOpeningPhotoUrl).HasMaxLength(1000);
            entity.Property(e => e.AfterOpeningPhotoUrl).HasMaxLength(1000);
            entity.Property(e => e.StillWaitingPings).HasColumnType("text");
            entity.Property(e => e.Status).HasConversion<int>().IsRequired();
            entity.Property(e => e.DispatchType).HasConversion<int>().IsRequired();
            entity.Property(e => e.TransactionAmount).HasPrecision(18, 2).IsRequired();
            entity.Property(e => e.FlaggedReviewReason).HasMaxLength(500);

            // IVR fields
            entity.Property(e => e.FullCodeHash).HasMaxLength(64);
            // IVR split codes: 12-digit code split 6+6 (seller handoff leg / buyer delivery leg).
            entity.Property(e => e.SellerPin).HasMaxLength(6);
            entity.Property(e => e.BuyerPin).HasMaxLength(6);
            entity.Property(e => e.DispatchCallSid).HasMaxLength(100);
            entity.Property(e => e.DeliveryCallSid).HasMaxLength(100);
            entity.Property(e => e.DispatchCallRecordingUrl).HasMaxLength(1000);
            entity.Property(e => e.DeliveryCallRecordingUrl).HasMaxLength(1000);
            entity.Property(e => e.LockedReason).HasMaxLength(200);

            entity.HasIndex(e => e.TransactionId).IsUnique();
            entity.HasIndex(e => e.RiderOrBusPhone);
            entity.HasIndex(e => e.DispatchCallSid);
            entity.HasIndex(e => e.DeliveryCallSid);
        });

        builder.Entity<ReturnRecord>(entity =>
        {
            entity.ToTable("return_records");

            entity.HasKey(e => e.Id);
            entity.Property(e => e.RiderOrBusName).HasMaxLength(200).IsRequired();
            entity.Property(e => e.RiderOrBusPhone).HasMaxLength(30).IsRequired();
            entity.Property(e => e.PickupStationName).HasMaxLength(200);
            entity.Property(e => e.ReturnPin).HasMaxLength(6).IsRequired();
            entity.Property(e => e.HandoffPhotoUrl).HasMaxLength(1000).IsRequired();
            entity.Property(e => e.Status).HasConversion<int>().IsRequired();
            entity.Property(e => e.FaultParty).HasConversion<int>().IsRequired();
            entity.Property(e => e.CostResponsibility).HasConversion<int>().IsRequired();
            entity.HasIndex(e => e.TransactionId).IsUnique();
            entity.HasIndex(e => e.DisputeId);
        });

        builder.Entity<RiderReputation>(entity =>
        {
            entity.ToTable("rider_reputation");

            entity.HasKey(e => e.Id);
            entity.Property(e => e.PhoneNumber).HasMaxLength(30).IsRequired();
            entity.HasIndex(e => e.PhoneNumber).IsUnique();
        });

        // ── IVR Call Log (Append-only, never updated) ──────────────

        builder.Entity<IvrCallLog>(entity =>
        {
            entity.ToTable("ivr_call_logs");

            entity.HasKey(e => e.Id);
            entity.Property(e => e.FromNumber).HasMaxLength(30).IsRequired();
            entity.Property(e => e.ToNumber).HasMaxLength(30).IsRequired();
            entity.Property(e => e.DtmfEnteredHash).HasMaxLength(64);
            entity.Property(e => e.ProviderCallSid).HasMaxLength(100);
            entity.Property(e => e.RecordingUrl).HasMaxLength(1000);
            entity.Property(e => e.Notes).HasMaxLength(500);
            entity.Property(e => e.Leg).HasConversion<int>().IsRequired();
            entity.Property(e => e.Direction).HasConversion<int>().IsRequired();
            entity.Property(e => e.Result).HasConversion<int>().IsRequired();
            entity.HasIndex(e => e.DeliveryRecordId);
            entity.HasIndex(e => e.ProviderCallSid);
            entity.HasIndex(e => e.CreatedAt);
        });

        // ── IVR Rate Limit Counter ─────────────────────────────────

        builder.Entity<IvrRateLimitCounter>(entity =>
        {
            entity.ToTable("ivr_rate_limit_counters");

            entity.HasKey(e => e.Id);
            entity.Property(e => e.WindowType).HasConversion<int>().IsRequired();
            entity.HasIndex(e => new { e.WindowStart, e.WindowType });
        });

        // ── Telephony Cost Log (Append-only, never updated) ───────

        builder.Entity<TelephonyCostLog>(entity =>
        {
            entity.ToTable("telephony_cost_logs");

            entity.HasKey(e => e.Id);
            entity.Property(e => e.CallSid).HasMaxLength(100).IsRequired();
            entity.Property(e => e.Provider).HasMaxLength(50).IsRequired();
            entity.Property(e => e.Currency).HasMaxLength(3).IsRequired();
            entity.Property(e => e.EstimatedCost).HasPrecision(18, 4).IsRequired();
            entity.Property(e => e.ActualCost).HasPrecision(18, 4);
            entity.Property(e => e.RatePerMinute).HasPrecision(18, 4).IsRequired();
            entity.Property(e => e.Notes).HasMaxLength(500);
            entity.Property(e => e.Leg).HasConversion<int>().IsRequired();
            entity.Property(e => e.Status).HasConversion<int>().IsRequired();
            entity.HasIndex(e => e.DeliveryRecordId);
            entity.HasIndex(e => e.CallSid);
            entity.HasIndex(e => e.Provider);
            entity.HasIndex(e => e.CreatedAt);
        });

        // ── Configurable Escrow Rules ───────────────────────────────

        builder.Entity<RuleDefinition>(entity =>
        {
            entity.ToTable("rule_definitions");

            entity.HasKey(e => e.Id);
            entity.Property(e => e.Label).HasMaxLength(200).IsRequired();
            entity.Property(e => e.TransitionName).HasMaxLength(50).IsRequired();
            entity.Property(e => e.Notes).HasMaxLength(500);
            entity.HasIndex(e => new { e.FromStatusCode, e.TransitionName }).HasFilter("\"IsEnabled\" = true");
        });
    }
}
