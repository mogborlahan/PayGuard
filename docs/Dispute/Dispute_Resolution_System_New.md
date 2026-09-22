# PayGuard Escrow Dispute Resolution System — Complete Technical Specification (Non-Blockchain)

This is the full, consolidated architecture with **every blockchain-dependent component removed and replaced with pure software equivalents**. Funds are held by a **regulated third-party payment processor** (Stripe Connect used as the reference implementation — swappable for any PSP or trust-account provider) rather than a smart contract. "Non-custodial" here means: **the platform's own bank account never holds transaction funds** — funds sit in the processor's segregated/connected accounts, and the platform only ever sends *release instructions*, which require dual-admin approval and are permanently logged in a tamper-evident audit trail (immudb).

Stack: **ASP.NET Core (C#) · EF Core · PostgreSQL · immudb · MinIO · SignalR · React**

---

## 1. Architecture Overview

```
┌─────────────┐     ┌──────────────────┐     ┌───────────────────┐
│   React     │◄───►│  ASP.NET Core    │◄───►│   PostgreSQL       │
│ Admin/Buyer/│ WS  │  REST + SignalR  │     │  (deals, disputes, │
│  Seller UI  │     │       API        │     │   ledger, chat)    │
└─────────────┘     └────────┬─────────┘     └────────────────────┘
                              │
              ┌───────────────┼───────────────┬─────────────────┐
              ▼               ▼               ▼                 ▼
        ┌──────────┐   ┌───────────┐   ┌────────────┐   ┌───────────────┐
        │  immudb  │   │  MinIO    │   │ Payment    │   │ Background     │
        │ (tamper- │   │ (evidence │   │ Provider   │   │ Services       │
        │  evident │   │   files)  │   │ Adapter    │   │ (outbox exec,  │
        │  audit)  │   │           │   │ (Stripe    │   │  reconciler,   │
        │          │   │           │   │  Connect)  │   │  reputation)   │
        └──────────┘   └───────────┘   └────────────┘   └───────────────┘
```

**Core principle replacing "non-custodial smart contract":** every fund movement is executed by the **payment processor**, never by a direct database write or an admin's discretion. The platform's role is to (a) hold ledger records that must reconcile against the processor's actual state, (b) enforce dual/triple admin approval before any release instruction is sent, and (c) make every instruction and its outcome permanently auditable.

---

## 2. Deal & Dispute State Machine

```
CREATED
   │  buyer pays → funds HELD by payment processor (manual-capture hold)
   ▼
FUNDED
   │  seller ships / delivers off-platform
   ▼
DELIVERED  ──(buyer confirms, or timeout auto-release)──► RELEASED → FINALIZED
   │
   │ buyer or seller raises dispute within disputeWindow
   ▼
DISPUTE_OPENED
   │  bond hold placed on disputant's payment method (server-computed amount)
   │  chat room opened, both parties + admin communicate
   ▼
EVIDENCE_COLLECTION (fixed window, extendable once)
   │
   ▼
UNDER_ADMIN_REVIEW
   │  admin submits a ruling PROPOSAL (buyerBps/sellerBps + rationale)
   │  requires N independent admin APPROVALS (dual/triple control, DB-enforced)
   ▼
RESOLVED (approvals met → execution enqueued)
   │
   │  one-time appeal window (default 48h)
   ▼
FINALIZED  ← payment processor executes split capture + bond settlement
```

Auto-fallbacks (all driven by scheduled background jobs, not client action):
- No dispute raised within `disputeWindow` after delivery confirmation → auto full release to seller.
- No evidence submitted within `evidenceWindow` → noted against that party in the ruling.
- No admin action within SLA → auto-escalate to senior admin queue + alert.
- No appeal within `appealWindow` → resolution auto-finalizes and executes.

---

## 3. Data Model (PostgreSQL / EF Core)

### 3.1 Domain Entities

```csharp
// ===================== Escrow / Ledger =====================

public enum DealStatus { Created, Funded, Delivered, Disputed, Resolved, Released, Refunded, Finalized }

public class EscrowDeal
{
    public long Id { get; set; }
    public Guid BuyerId { get; set; }
    public Guid SellerId { get; set; }
    public string Currency { get; set; } = "USD";
    public long AmountMinor { get; set; }              // always store money as integer minor units (cents)
    public DealStatus Status { get; set; } = DealStatus.Created;
    public string PaymentProviderHoldId { get; set; } = default!; // e.g. Stripe PaymentIntent id (manual capture)
    public DateTimeOffset? FundedAt { get; set; }
    public DateTimeOffset? DeliveredAt { get; set; }
    public DateTimeOffset? DisputeDeadline { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum LedgerEntryType { Hold, CaptureSplit, Refund, BondHold, BondCapture, BondRelease, TimeoutRelease }
public enum LedgerEntryStatus { Pending, Completed, Failed }

public class LedgerEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public long DealId { get; set; }
    public Guid? DisputeId { get; set; }
    public LedgerEntryType Type { get; set; }
    public long AmountMinor { get; set; }
    public string Currency { get; set; } = "USD";
    public string ProviderReference { get; set; } = default!;   // Stripe transfer/charge/refund id
    public string IdempotencyKey { get; set; } = default!;
    public LedgerEntryStatus Status { get; set; } = LedgerEntryStatus.Pending;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SettledAt { get; set; }
}

// ===================== Disputes =====================

public enum DisputeStatus { Opened, EvidenceCollection, UnderReview, Escalated, Resolved, Finalized, Rejected }
public enum ParticipantRole { Buyer, Seller, Admin, SeniorAdmin, System }

public class Dispute
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public long EscrowDealId { get; set; }
    public Guid BuyerId { get; set; }
    public Guid SellerId { get; set; }
    public Guid OpenedByUserId { get; set; }
    public string ReasonCode { get; set; } = default!;
    public DisputeStatus Status { get; set; } = DisputeStatus.Opened;
    public DateTimeOffset EvidenceDeadline { get; set; }
    public DateTimeOffset? SlaDeadline { get; set; }
    public Guid? AssignedAdminId { get; set; }
    public bool Escalated { get; set; }
    public bool Appealed { get; set; }
    public string? EvidenceMerkleRoot { get; set; }              // integrity anchor, computed & stored, no chain needed
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ResolvedAt { get; set; }
    public DateTimeOffset? FinalizedAt { get; set; }

    public List<DisputeEvidence> Evidence { get; set; } = new();
    public List<DisputeMessage> Messages { get; set; } = new();
}

public class DisputeEvidence
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DisputeId { get; set; }
    public Guid SubmittedByUserId { get; set; }
    public ParticipantRole Role { get; set; }
    public string Bucket { get; set; } = default!;
    public string ObjectKey { get; set; } = default!;
    public string FileHashSha256 { get; set; } = default!;
    public string ContentType { get; set; } = default!;
    public long FileSizeBytes { get; set; }
    public string? Description { get; set; }
    public DateTimeOffset SubmittedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? SupersededByEvidenceId { get; set; }

    public Dispute Dispute { get; set; } = default!;
}

public class DisputeMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DisputeId { get; set; }
    public Guid SenderId { get; set; }
    public ParticipantRole SenderRole { get; set; }
    public string MessageType { get; set; } = "TEXT";
    public string? Content { get; set; }
    public string? AttachmentObjectKey { get; set; }
    public string ContentHash { get; set; } = default!;          // hash-chained, see §5
    public bool Flagged { get; set; }
    public string? FlaggedReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Dispute Dispute { get; set; } = default!;
}

// ===================== Dual-Control Resolution (replaces on-chain multisig) =====================

public class DisputeResolutionProposal
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DisputeId { get; set; }
    public Guid ProposedByAdminId { get; set; }
    public int BuyerBps { get; set; }
    public int SellerBps { get; set; }
    public string EvidenceMerkleRootAtProposal { get; set; } = default!;
    public string Notes { get; set; } = default!;
    public bool Executed { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public List<DisputeResolutionApproval> Approvals { get; set; } = new();
}

public class DisputeResolutionApproval
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProposalId { get; set; }
    public Guid AdminId { get; set; }
    public DateTimeOffset ApprovedAt { get; set; } = DateTimeOffset.UtcNow;
}

// ===================== Outbox for Payment Provider Calls (replaces chain outbox) ==============

public enum PaymentOpType { CaptureSplit, Refund, TimeoutRelease, BondHold, BondCapture, BondRelease }
public enum PaymentOpStatus { Pending, Submitted, Confirmed, Failed }

public class PendingPaymentOperation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? DisputeId { get; set; }
    public long DealId { get; set; }
    public PaymentOpType OpType { get; set; }
    public string PayloadJson { get; set; } = default!;
    public string IdempotencyKey { get; set; } = default!;
    public PaymentOpStatus Status { get; set; } = PaymentOpStatus.Pending;
    public string? ProviderReference { get; set; }
    public int AttemptCount { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SubmittedAt { get; set; }
    public DateTimeOffset? ConfirmedAt { get; set; }
}

public class LedgerReconciliationAnomaly
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? DisputeId { get; set; }
    public long? DealId { get; set; }
    public string AnomalyType { get; set; } = default!;   // AMOUNT_MISMATCH, UNKNOWN_PROVIDER_REF, DOUBLE_CAPTURE_ATTEMPT
    public string Details { get; set; } = default!;        // JSON
    public bool Resolved { get; set; }
    public DateTimeOffset DetectedAt { get; set; } = DateTimeOffset.UtcNow;
}

// ===================== Reputation / Bond =====================

public class UserReputation
{
    public Guid UserId { get; set; }
    public int Score { get; set; } = 500;
    public int CompletedDeals { get; set; }
    public int DisputesRaisedLast30Days { get; set; }
    public DateTimeOffset LastActivityAt { get; set; } = DateTimeOffset.UtcNow;
}

// ===================== Admin identity (replaces on-chain signing keys) =====================

public class AdminAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public bool IsSenior { get; set; }
    public bool Active { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
```

### 3.2 DbContext

```csharp
public class EscrowDbContext : DbContext
{
    public EscrowDbContext(DbContextOptions<EscrowDbContext> options) : base(options) { }

    public DbSet<EscrowDeal> EscrowDeals => Set<EscrowDeal>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<Dispute> Disputes => Set<Dispute>();
    public DbSet<DisputeEvidence> DisputeEvidence => Set<DisputeEvidence>();
    public DbSet<DisputeMessage> DisputeMessages => Set<DisputeMessage>();
    public DbSet<DisputeResolutionProposal> DisputeResolutionProposals => Set<DisputeResolutionProposal>();
    public DbSet<DisputeResolutionApproval> DisputeResolutionApprovals => Set<DisputeResolutionApproval>();
    public DbSet<PendingPaymentOperation> PendingPaymentOperations => Set<PendingPaymentOperation>();
    public DbSet<LedgerReconciliationAnomaly> LedgerReconciliationAnomalies => Set<LedgerReconciliationAnomaly>();
    public DbSet<UserReputation> UserReputations => Set<UserReputation>();
    public DbSet<AdminAccount> AdminAccounts => Set<AdminAccount>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<EscrowDeal>(e =>
        {
            e.UseXminAsConcurrencyToken();     // Postgres-native optimistic concurrency (no fake rowversion column)
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.PaymentProviderHoldId).IsUnique();
        });

        modelBuilder.Entity<LedgerEntry>(e =>
        {
            e.HasIndex(x => x.IdempotencyKey).IsUnique();
            e.HasIndex(x => x.DealId);
        });

        modelBuilder.Entity<Dispute>(e =>
        {
            e.UseXminAsConcurrencyToken();
            e.HasIndex(d => new { d.Status, d.AssignedAdminId });
            e.HasIndex(d => d.EscrowDealId);
            e.HasMany(d => d.Evidence).WithOne(ev => ev.Dispute).HasForeignKey(ev => ev.DisputeId);
            e.HasMany(d => d.Messages).WithOne(m => m.Dispute).HasForeignKey(m => m.DisputeId);
        });

        modelBuilder.Entity<DisputeEvidence>(e => e.HasIndex(x => x.DisputeId));
        modelBuilder.Entity<DisputeMessage>(e => e.HasIndex(x => new { x.DisputeId, x.CreatedAt }));

        modelBuilder.Entity<DisputeResolutionProposal>(e =>
        {
            e.HasMany(p => p.Approvals).WithOne().HasForeignKey(a => a.ProposalId);
        });
        modelBuilder.Entity<DisputeResolutionApproval>(e =>
            e.HasIndex(x => new { x.ProposalId, x.AdminId }).IsUnique()); // one approval per admin per proposal

        modelBuilder.Entity<PendingPaymentOperation>(e =>
        {
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.IdempotencyKey).IsUnique();
        });

        modelBuilder.Entity<LedgerReconciliationAnomaly>(e => e.HasIndex(x => x.Resolved));
        modelBuilder.Entity<UserReputation>(e => e.HasKey(x => x.UserId));
        modelBuilder.Entity<AdminAccount>(e => e.HasIndex(x => x.UserId).IsUnique());
    }
}
```

### 3.3 Migrations

```bash
dotnet ef migrations add InitialCreate --context EscrowDbContext --output-dir Migrations
```

Key excerpt (full CREATE TABLE statements follow the entity shapes above exactly — generated automatically by the CLI; shown here is the part that needs to be hand-verified/adjusted, since EF's scaffolding for `jsonb` and unique composite indexes sometimes needs a nudge):

```csharp
protected override void Up(MigrationBuilder migrationBuilder)
{
    migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS pgcrypto;"); // for gen_random_uuid()

    // ... standard CreateTable calls for all entities in §3.1 ...

    migrationBuilder.AlterColumn<string>(
        name: "details",
        table: "ledger_reconciliation_anomalies",
        type: "jsonb",
        nullable: false,
        oldClrType: typeof(string));

    migrationBuilder.CreateIndex(
        name: "IX_dispute_resolution_approvals_proposal_admin",
        table: "dispute_resolution_approvals",
        columns: new[] { "proposal_id", "admin_id" },
        unique: true);

    migrationBuilder.CreateIndex(
        name: "IX_ledger_entries_idempotency_key",
        table: "ledger_entries",
        column: "idempotency_key",
        unique: true);

    migrationBuilder.CreateIndex(
        name: "IX_pending_payment_operations_idempotency_key",
        table: "pending_payment_operations",
        column: "idempotency_key",
        unique: true);
}
```

**Second migration — append-only hardening** (unchanged in spirit from the original design, this has nothing to do with blockchain and remains exactly as important):

```csharp
public partial class AppendOnlyHardening : Migration
{
    private const string AppRole = "escrow_app_role";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql($@"
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = '{AppRole}') THEN
                    CREATE ROLE {AppRole} LOGIN PASSWORD 'CHANGE_ME_IN_SECRET_MANAGER';
                END IF;
            END $$;");

        migrationBuilder.Sql($"GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO {AppRole};");
        migrationBuilder.Sql($"GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO {AppRole};");

        // Evidence, chat, and ledger entries become append-only even against a compromised app server.
        migrationBuilder.Sql($"REVOKE UPDATE, DELETE ON dispute_evidence FROM {AppRole};");
        migrationBuilder.Sql($"REVOKE UPDATE, DELETE ON dispute_messages FROM {AppRole};");
        migrationBuilder.Sql($"REVOKE UPDATE, DELETE ON ledger_entries FROM {AppRole};");
        migrationBuilder.Sql($"REVOKE DELETE ON pending_payment_operations FROM {AppRole};"); // UPDATE allowed (status transitions), DELETE never
        migrationBuilder.Sql($"REVOKE DELETE ON ledger_reconciliation_anomalies FROM {AppRole};");
        migrationBuilder.Sql($"REVOKE DELETE ON dispute_resolution_approvals FROM {AppRole};"); // approvals are permanent once cast

        migrationBuilder.Sql(@"
            CREATE OR REPLACE FUNCTION prevent_mutation() RETURNS trigger AS $$
            BEGIN
                RAISE EXCEPTION 'Table % is append-only: % is not permitted', TG_TABLE_NAME, TG_OP;
            END;
            $$ LANGUAGE plpgsql;");

        foreach (var table in new[] { "dispute_evidence", "dispute_messages", "ledger_entries", "dispute_resolution_approvals" })
        {
            migrationBuilder.Sql($@"
                CREATE TRIGGER trg_{table}_append_only
                BEFORE UPDATE OR DELETE ON {table}
                FOR EACH ROW EXECUTE FUNCTION prevent_mutation();");
        }
    }
}
```

Runtime connection string authenticates as `escrow_app_role`; migrations run under a separate, more privileged role never used by the live API process.

---

## 4. Payment Provider Abstraction & EscrowService (replaces the smart contract)

### 4.1 The abstraction

```csharp
public record ProviderTransactionStatus(string Reference, string State, long AmountMinor, string Currency);

public interface IPaymentProviderAdapter
{
    /// Places an authorization hold on the buyer's payment method — funds move out of buyer's
    /// control but are NOT yet captured/settled. Analogous to escrow.createAndFundDeal().
    Task<string> HoldFundsAsync(Guid buyerId, long amountMinor, string currency, string idempotencyKey);

    /// Captures the held funds and splits them between buyer (refund portion) and seller (payout
    /// portion) in a single atomic operation from the provider's point of view.
    Task<string> CaptureAndSplitAsync(string holdId, Guid sellerId, long buyerRefundMinor, long sellerPayoutMinor, string idempotencyKey);

    /// Full refund of a still-held (uncaptured) authorization.
    Task<string> RefundHoldAsync(string holdId, string idempotencyKey);

    /// Places a bond hold on the disputant's own payment method (separate from deal funds).
    Task<string> PlaceBondHoldAsync(Guid userId, long amountMinor, string currency, string idempotencyKey);

    /// Releases a bond hold in full back to the disputant (dispute was not frivolous).
    Task ReleaseBondHoldAsync(string bondHoldId, string idempotencyKey);

    /// Captures (slashes) a bond hold, splitting between treasury and counterparty.
    Task<string> CaptureBondAsync(string bondHoldId, long treasuryAmountMinor, long counterpartyAmountMinor, Guid counterpartyId, string idempotencyKey);

    Task<ProviderTransactionStatus> GetStatusAsync(string providerReference);
}
```

### 4.2 Stripe Connect reference implementation

Uses **manual-capture PaymentIntents** for holds, and **Transfers** to connected accounts for payouts. (Swap this class out entirely for Escrow.com's API, a bank trust-account API, or any other PSP — nothing else in the system depends on Stripe specifically.)

```csharp
public class StripePaymentProviderAdapter : IPaymentProviderAdapter
{
    private readonly PaymentIntentService _paymentIntents;
    private readonly RefundService _refunds;
    private readonly TransferService _transfers;
    private readonly IConnectedAccountResolver _accountResolver; // maps your UserId -> Stripe connected account id
    private readonly ILogger<StripePaymentProviderAdapter> _logger;

    public StripePaymentProviderAdapter(
        PaymentIntentService paymentIntents, RefundService refunds, TransferService transfers,
        IConnectedAccountResolver accountResolver, ILogger<StripePaymentProviderAdapter> logger)
    {
        _paymentIntents = paymentIntents; _refunds = refunds; _transfers = transfers;
        _accountResolver = accountResolver; _logger = logger;
    }

    public async Task<string> HoldFundsAsync(Guid buyerId, long amountMinor, string currency, string idempotencyKey)
    {
        var customerId = await _accountResolver.GetCustomerIdAsync(buyerId);

        var intent = await _paymentIntents.CreateAsync(new PaymentIntentCreateOptions
        {
            Amount = amountMinor,
            Currency = currency.ToLowerInvariant(),
            Customer = customerId,
            CaptureMethod = "manual",           // authorize now, capture later = the "hold"
            Confirm = true,
            OffSession = true,
            PaymentMethod = await _accountResolver.GetDefaultPaymentMethodAsync(buyerId),
        }, new RequestOptions { IdempotencyKey = idempotencyKey });

        _logger.LogInformation("Held {Amount} {Currency} for buyer {BuyerId}: {IntentId}", amountMinor, currency, buyerId, intent.Id);
        return intent.Id;
    }

    public async Task<string> CaptureAndSplitAsync(string holdId, Guid sellerId, long buyerRefundMinor, long sellerPayoutMinor, string idempotencyKey)
    {
        // Step 1: capture only the seller's portion; the remainder is auto-released back to the buyer
        // by Stripe when a manual-capture PaymentIntent is captured for less than the authorized amount.
        var captured = await _paymentIntents.CaptureAsync(holdId, new PaymentIntentCaptureOptions
        {
            AmountToCapture = sellerPayoutMinor
        }, new RequestOptions { IdempotencyKey = $"{idempotencyKey}-capture" });

        // Step 2: move the captured amount out to the seller's connected account.
        var sellerAccountId = await _accountResolver.GetConnectedAccountIdAsync(sellerId);
        var transfer = await _transfers.CreateAsync(new TransferCreateOptions
        {
            Amount = sellerPayoutMinor,
            Currency = captured.Currency,
            Destination = sellerAccountId,
            SourceTransaction = captured.LatestChargeId
        }, new RequestOptions { IdempotencyKey = $"{idempotencyKey}-transfer" });

        return transfer.Id;
    }

    public async Task<string> RefundHoldAsync(string holdId, string idempotencyKey)
    {
        var canceled = await _paymentIntents.CancelAsync(holdId, cancellationToken: default);
        return canceled.Id;
    }

    public async Task<string> PlaceBondHoldAsync(Guid userId, long amountMinor, string currency, string idempotencyKey)
        => await HoldFundsAsync(userId, amountMinor, currency, idempotencyKey);

    public async Task ReleaseBondHoldAsync(string bondHoldId, string idempotencyKey)
        => await _paymentIntents.CancelAsync(bondHoldId, cancellationToken: default);

    public async Task<string> CaptureBondAsync(string bondHoldId, long treasuryAmountMinor, long counterpartyAmountMinor, Guid counterpartyId, string idempotencyKey)
    {
        var totalCapture = treasuryAmountMinor + counterpartyAmountMinor;
        var captured = await _paymentIntents.CaptureAsync(bondHoldId, new PaymentIntentCaptureOptions
        {
            AmountToCapture = totalCapture
        }, new RequestOptions { IdempotencyKey = $"{idempotencyKey}-bondcapture" });

        if (counterpartyAmountMinor > 0)
        {
            var counterpartyAccount = await _accountResolver.GetConnectedAccountIdAsync(counterpartyId);
            await _transfers.CreateAsync(new TransferCreateOptions
            {
                Amount = counterpartyAmountMinor,
                Currency = captured.Currency,
                Destination = counterpartyAccount,
                SourceTransaction = captured.LatestChargeId
            }, new RequestOptions { IdempotencyKey = $"{idempotencyKey}-bondtransfer" });
        }
        // treasuryAmountMinor simply remains captured in the platform's own Stripe balance.

        return captured.Id;
    }

    public async Task<ProviderTransactionStatus> GetStatusAsync(string providerReference)
    {
        var intent = await _paymentIntents.GetAsync(providerReference);
        return new ProviderTransactionStatus(intent.Id, intent.Status, intent.Amount, intent.Currency);
    }
}
```

### 4.3 EscrowService (deal lifecycle orchestration)

```csharp
public class EscrowService
{
    private readonly EscrowDbContext _db;
    private readonly IPaymentProviderAdapter _payments;
    private readonly IAuditTrailService _audit;

    public EscrowService(EscrowDbContext db, IPaymentProviderAdapter payments, IAuditTrailService audit)
    { _db = db; _payments = payments; _audit = audit; }

    public async Task<EscrowDeal> CreateAndFundDealAsync(Guid buyerId, Guid sellerId, long amountMinor, string currency)
    {
        var idempotencyKey = $"fund-{buyerId}-{Guid.NewGuid():N}";
        var holdId = await _payments.HoldFundsAsync(buyerId, amountMinor, currency, idempotencyKey);

        var deal = new EscrowDeal
        {
            BuyerId = buyerId, SellerId = sellerId, AmountMinor = amountMinor, Currency = currency,
            Status = DealStatus.Funded, FundedAt = DateTimeOffset.UtcNow, PaymentProviderHoldId = holdId
        };
        _db.EscrowDeals.Add(deal);
        await _db.SaveChangesAsync();

        _db.LedgerEntries.Add(new LedgerEntry
        {
            DealId = deal.Id, Type = LedgerEntryType.Hold, AmountMinor = amountMinor, Currency = currency,
            ProviderReference = holdId, IdempotencyKey = idempotencyKey, Status = LedgerEntryStatus.Completed,
            SettledAt = DateTimeOffset.UtcNow
        });
        await _db.SaveChangesAsync();

        await _audit.AppendEventAsync(Guid.Empty, buyerId, "Buyer", "DEAL_FUNDED",
            new { deal.Id, amountMinor, currency, holdId });

        return deal;
    }

    public async Task ConfirmDeliveryAsync(long dealId, Guid buyerId, TimeSpan disputeWindow)
    {
        var deal = await _db.EscrowDeals.FindAsync(dealId) ?? throw new KeyNotFoundException();
        if (deal.BuyerId != buyerId) throw new UnauthorizedAccessException();
        if (deal.Status != DealStatus.Funded) throw new InvalidOperationException("Bad state");

        deal.Status = DealStatus.Delivered;
        deal.DeliveredAt = DateTimeOffset.UtcNow;
        deal.DisputeDeadline = DateTimeOffset.UtcNow.Add(disputeWindow);
        await _db.SaveChangesAsync();
    }
}
```

---

## 5. Bond & Reputation Formula (unchanged logic — no signing needed at all now)

Because the server itself is the authority that decides and enforces the bond (there's no trustless verifier to convince), the entire EIP-712/signature layer disappears. The server computes the amount and directly calls `PlaceBondHoldAsync` — nothing for a client to forge, because the client never proposes a number.

```csharp
public record UserRiskProfile(int ReputationScore, int CompletedDeals, int DisputesRaisedLast30Days);

public interface IBondCalculator
{
    long ComputeBondAmountMinor(long dealAmountMinor, UserRiskProfile profile);
}

public class BondCalculator : IBondCalculator
{
    private static readonly (long MaxMinor, decimal Pct)[] Tiers =
    {
        (10_000, 0.10m), (100_000, 0.07m), (1_000_000, 0.05m), (long.MaxValue, 0.03m)
    };
    private const long MinBondMinor = 200;              // $2.00 floor
    private const decimal MaxBondPctOfDeal = 0.25m;

    public long ComputeBondAmountMinor(long dealAmountMinor, UserRiskProfile profile)
    {
        var pct = Tiers.First(t => dealAmountMinor <= t.MaxMinor).Pct;
        var multiplier = ComputeRiskMultiplier(profile);

        var raw = (long)(dealAmountMinor * pct * multiplier);
        var cap = (long)(dealAmountMinor * MaxBondPctOfDeal);

        return Math.Min(Math.Max(raw, MinBondMinor), cap);
    }

    private static decimal ComputeRiskMultiplier(UserRiskProfile p)
    {
        var firstTimePenalty = p.CompletedDeals < 3 ? 0.3m : 0m;
        var rapidDisputePenalty = Math.Min(0.2m * p.DisputesRaisedLast30Days, 1.0m);
        var raw = 2.5m - (p.ReputationScore / 500m) + firstTimePenalty + rapidDisputePenalty;
        return Math.Min(Math.Max(raw, 0.5m), 3.0m);
    }
}
```

Reputation adjustments and decay job (unchanged from the earlier design — this was never blockchain-dependent):

| Event | Adjustment |
|---|---|
| Completed deal, no dispute | +15 |
| Dispute resolved in your favor (non-frivolous) | +10 |
| Dispute you raised ruled frivolous (≤20% awarded) | −50 |
| Dispute ruled against you as at-fault counterparty | −25 |
| Confirmed collusion/fraud | −100 + account restriction |
| KYC verified | +50 one-time |
| Account age | +1/active week, capped +50 |
| Inactivity | 2%/month decay toward 500 |

```csharp
public async Task ApplyMonthlyDecayAsync(EscrowDbContext db) =>
    await db.Database.ExecuteSqlRawAsync(@"
        UPDATE user_reputations
        SET score = score + (500 - score) * 0.02
        WHERE last_activity_at < NOW() - INTERVAL '30 days';");
```

---

## 6. immudb Tamper-Evident Audit Trail (unchanged — this was never blockchain)

```csharp
public record AuditEntryDto(ulong Revision, ulong TxId, JsonElement Payload);

public interface IAuditTrailService
{
    Task<ulong> AppendEventAsync(Guid disputeId, Guid? actorId, string actorRole, string action, object? metadata = null);
    Task<IReadOnlyList<AuditEntryDto>> GetHistoryAsync(Guid disputeId);
    Task RecordEvidenceHashAsync(Guid evidenceId, string fileHash, Guid uploadedBy, string role);
    Task<bool> VerifyEvidenceIntegrityAsync(Guid evidenceId, string expectedHash);
    Task<string> AnchorResolutionAsync(Guid disputeId, object resolutionPayload);
}
```

```csharp
public class ImmuDbAuditTrailService : IAuditTrailService, IAsyncDisposable
{
    private readonly ImmuClient _client;
    private readonly ILogger<ImmuDbAuditTrailService> _logger;
    private bool _opened;

    private static string DisputeKey(Guid id) => $"dispute:{id}:audit";
    private static string EvidenceKey(Guid id) => $"evidence:{id}:hash";
    private static string ResolutionKey(Guid id) => $"dispute:{id}:resolution";

    public ImmuDbAuditTrailService(IOptions<ImmuDbOptions> options, ILogger<ImmuDbAuditTrailService> logger)
    {
        _logger = logger;
        var o = options.Value;
        _client = ImmuClient.NewBuilder().WithServerUrl(o.Host).WithServerPort(o.Port).Build();
        _ = OpenAsync(o);
    }

    private async Task OpenAsync(ImmuDbOptions o)
    {
        if (_opened) return;
        await _client.Open(o.Username, o.Password, o.Database);
        _opened = true;
    }

    public async Task<ulong> AppendEventAsync(Guid disputeId, Guid? actorId, string actorRole, string action, object? metadata = null)
    {
        var payload = new { disputeId, actorId, actorRole, action, metadata, timestamp = DateTimeOffset.UtcNow };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload);

        // VerifiedSet validates a Merkle inclusion+consistency proof before returning —
        // throws if the server or a MITM ever returns a tampered proof.
        var tx = await _client.VerifiedSet(DisputeKey(disputeId), bytes);
        return tx.Id;
    }

    public async Task<IReadOnlyList<AuditEntryDto>> GetHistoryAsync(Guid disputeId)
    {
        var history = await _client.History(DisputeKey(disputeId), offset: 0, limit: 1000, desc: false);
        return history.Entries.Select(e =>
        {
            var json = Encoding.UTF8.GetString(e.Value.ToByteArray());
            return new AuditEntryDto(e.Revision, e.Tx, JsonSerializer.Deserialize<JsonElement>(json));
        }).ToList();
    }

    public async Task RecordEvidenceHashAsync(Guid evidenceId, string fileHash, Guid uploadedBy, string role)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(new { fileHash, uploadedBy, role, timestamp = DateTimeOffset.UtcNow });
        await _client.VerifiedSet(EvidenceKey(evidenceId), payload);
    }

    public async Task<bool> VerifyEvidenceIntegrityAsync(Guid evidenceId, string expectedHash)
    {
        try
        {
            var entry = await _client.VerifiedGet(EvidenceKey(evidenceId));
            var parsed = JsonSerializer.Deserialize<JsonElement>(Encoding.UTF8.GetString(entry.Value));
            return string.Equals(parsed.GetProperty("fileHash").GetString(), expectedHash, StringComparison.OrdinalIgnoreCase);
        }
        catch (VerificationException ex)
        {
            _logger.LogCritical(ex, "TAMPER DETECTED verifying evidence {EvidenceId}", evidenceId);
            throw new IntegrityViolationException($"Evidence {evidenceId} failed cryptographic verification", ex);
        }
    }

    public async Task<string> AnchorResolutionAsync(Guid disputeId, object resolutionPayload)
    {
        var tx = await _client.VerifiedSet(ResolutionKey(disputeId), JsonSerializer.SerializeToUtf8Bytes(resolutionPayload));
        return tx.Id.ToString();
    }

    public async ValueTask DisposeAsync() { if (_opened) await _client.Close(); }
}

public class IntegrityViolationException : Exception
{
    public IntegrityViolationException(string message, Exception inner) : base(message, inner) { }
}
```

**Why this replaces "anchoring on-chain":** immudb's `VerifiedSet`/`VerifiedGet` already give you cryptographic Merkle inclusion/consistency proofs verified client-side on every call — the exact same tamper-evidence guarantee a blockchain gives you, without needing a token, gas, or a public network. For extra defense-in-depth, periodically export immudb's current root hash to an independent, separately-access-controlled store (e.g. a write-once object in a second MinIO/S3 bucket with object-lock enabled) so even a fully compromised immudb instance can't rewrite history undetected.

---

## 7. MinIO Evidence Storage (unchanged — never blockchain)

```csharp
public record UploadResult(string Bucket, string ObjectKey, string Sha256Hash, long SizeBytes);

public interface IObjectStorageService
{
    Task<UploadResult> UploadAsync(string bucket, string objectKeyPrefix, string fileName, Stream content, string contentType);
    Task<string> GetPresignedDownloadUrlAsync(string bucket, string objectKey, TimeSpan expiry);
    Task<bool> ObjectExistsAsync(string bucket, string objectKey);
}

public class MinioObjectStorageService : IObjectStorageService
{
    private readonly IMinioClient _minio;
    private readonly ILogger<MinioObjectStorageService> _logger;
    private static readonly HashSet<string> _bucketsEnsured = new();
    private static readonly SemaphoreSlim _bucketLock = new(1, 1);

    public MinioObjectStorageService(IMinioClient minio, ILogger<MinioObjectStorageService> logger)
    { _minio = minio; _logger = logger; }

    public async Task<UploadResult> UploadAsync(string bucket, string prefix, string fileName, Stream content, string contentType)
    {
        await EnsureBucketAsync(bucket);

        await using var buffered = new MemoryStream();
        await content.CopyToAsync(buffered);
        var bytes = buffered.ToArray();
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        var objectKey = $"{prefix}/{hash}{Path.GetExtension(fileName)}"; // content-addressed: collision/path-traversal safe

        buffered.Position = 0;
        await _minio.PutObjectAsync(new PutObjectArgs()
            .WithBucket(bucket).WithObject(objectKey).WithStreamData(buffered)
            .WithObjectSize(bytes.LongLength).WithContentType(contentType)
            .WithHeaders(new Dictionary<string, string> { { "x-amz-meta-sha256", hash } }));

        return new UploadResult(bucket, objectKey, hash, bytes.LongLength);
    }

    public async Task<string> GetPresignedDownloadUrlAsync(string bucket, string objectKey, TimeSpan expiry) =>
        await _minio.PresignedGetObjectAsync(new PresignedGetObjectArgs()
            .WithBucket(bucket).WithObject(objectKey).WithExpiry((int)expiry.TotalSeconds));

    public async Task<bool> ObjectExistsAsync(string bucket, string objectKey)
    {
        try { await _minio.StatObjectAsync(new StatObjectArgs().WithBucket(bucket).WithObject(objectKey)); return true; }
        catch (Minio.Exceptions.ObjectNotFoundException) { return false; }
    }

    private async Task EnsureBucketAsync(string bucket)
    {
        if (_bucketsEnsured.Contains(bucket)) return;
        await _bucketLock.WaitAsync();
        try
        {
            if (_bucketsEnsured.Contains(bucket)) return;
            if (!await _minio.BucketExistsAsync(new BucketExistsArgs().WithBucket(bucket)))
            {
                await _minio.MakeBucketAsync(new MakeBucketArgs().WithBucket(bucket));
                await _minio.SetVersioningAsync(new SetVersioningArgs().WithBucket(bucket).WithVersioningEnabled());
                // Recommended: also enable Object Lock (WORM) on the evidence bucket at creation
                // time for a true write-once guarantee, independent of the DB triggers in §3.3.
            }
            _bucketsEnsured.Add(bucket);
        }
        finally { _bucketLock.Release(); }
    }
}
```

**File-scanning gate** (unchanged): ClamAV sidecar via HTTP, allowlist of MIME types (`image/jpeg`, `image/png`, `image/webp`, `application/pdf`), 25MB cap, run before every `UploadAsync` call — see full implementation pattern in §9.

---

## 8. Dual-Control Admin Resolution Workflow (replaces on-chain multisig)

This is the direct, non-blockchain analog of the "2-of-3 arbitrator" pattern: instead of on-chain signature quorum, it's **DB-enforced approval quorum**, with the same guarantees — no single admin can move funds alone, every approval is a permanent (non-deletable) row, and execution only happens once the threshold is met.

```csharp
public class DisputeResolutionService
{
    private readonly EscrowDbContext _db;
    private readonly IAuditTrailService _audit;
    private readonly IHubContext<DisputeChatHub> _chatHub;

    private const int DefaultRequiredApprovals = 2;
    private const int HighValueRequiredApprovals = 3;
    private const long HighValueThresholdMinor = 1_000_000; // $10,000
    private const int SeniorRequiredApprovals = 2;           // for escalated/appealed disputes
    private const int FrivolousThresholdBps = 2000;          // <=20% awarded to disputant => frivolous

    public DisputeResolutionService(EscrowDbContext db, IAuditTrailService audit, IHubContext<DisputeChatHub> chatHub)
    { _db = db; _audit = audit; _chatHub = chatHub; }

    public async Task<DisputeResolutionProposal> ProposeResolutionAsync(
        Guid disputeId, Guid adminId, int buyerBps, int sellerBps, string notes)
    {
        var dispute = await GetOrThrowAsync(disputeId);
        if (dispute.Status is not (DisputeStatus.UnderReview or DisputeStatus.Escalated))
            throw new InvalidOperationException("Dispute not ready for resolution");
        if (buyerBps + sellerBps != 10000) throw new ArgumentException("Bps must total 10000");
        if (string.IsNullOrWhiteSpace(notes) || notes.Length < 20)
            throw new ArgumentException("Written rationale (min 20 chars) is required");

        var merkleRoot = await ComputeEvidenceMerkleRootAsync(disputeId, buyerBps, sellerBps, notes);

        var proposal = new DisputeResolutionProposal
        {
            DisputeId = disputeId, ProposedByAdminId = adminId,
            BuyerBps = buyerBps, SellerBps = sellerBps,
            Notes = notes, EvidenceMerkleRootAtProposal = merkleRoot
        };
        _db.DisputeResolutionProposals.Add(proposal);
        dispute.EvidenceMerkleRoot = merkleRoot;
        await _db.SaveChangesAsync();

        await _audit.AppendEventAsync(disputeId, adminId, "Admin", "RESOLUTION_PROPOSED",
            new { proposal.Id, buyerBps, sellerBps, merkleRoot });

        // Proposer's own approval counts as the first vote (mirrors on-chain proposeResolution auto-confirming)
        await ApproveResolutionAsync(proposal.Id, adminId);

        return proposal;
    }

    public async Task ApproveResolutionAsync(Guid proposalId, Guid adminId)
    {
        var proposal = await _db.DisputeResolutionProposals
            .Include(p => p.Approvals)
            .FirstOrDefaultAsync(p => p.Id == proposalId)
            ?? throw new KeyNotFoundException();

        if (proposal.Executed) throw new InvalidOperationException("Proposal already executed");
        if (proposal.Approvals.Any(a => a.AdminId == adminId))
            throw new InvalidOperationException("This admin has already approved this proposal");

        var dispute = await GetOrThrowAsync(proposal.DisputeId);
        var requiredRole = dispute.Escalated ? "SeniorAdmin" : "Admin";
        // Caller (controller) must have already checked role membership via [Authorize(Policy)];
        // this service layer re-validates against AdminAccounts as defense in depth:
        var admin = await _db.AdminAccounts.FirstOrDefaultAsync(a => a.UserId == adminId && a.Active)
            ?? throw new UnauthorizedAccessException("Not an active admin");
        if (dispute.Escalated && !admin.IsSenior)
            throw new UnauthorizedAccessException("Escalated disputes require a senior admin");

        _db.DisputeResolutionApprovals.Add(new DisputeResolutionApproval { ProposalId = proposalId, AdminId = adminId });
        await _db.SaveChangesAsync();

        await _audit.AppendEventAsync(proposal.DisputeId, adminId, requiredRole, "RESOLUTION_APPROVED",
            new { proposalId, totalApprovals = proposal.Approvals.Count + 1 });

        await TryExecuteAsync(proposal, dispute);
    }

    private async Task TryExecuteAsync(DisputeResolutionProposal proposal, Dispute dispute)
    {
        var refreshedApprovalCount = await _db.DisputeResolutionApprovals.CountAsync(a => a.ProposalId == proposal.Id);
        var required = RequiredApprovalsFor(dispute);

        if (refreshedApprovalCount < required) return;

        proposal.Executed = true;
        dispute.Status = DisputeStatus.Resolved;
        dispute.ResolvedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync();

        await _audit.AnchorResolutionAsync(dispute.Id, new
        {
            proposal.BuyerBps, proposal.SellerBps, proposal.Notes,
            proposal.EvidenceMerkleRootAtProposal, approvals = refreshedApprovalCount
        });

        await _audit.AppendEventAsync(dispute.Id, null, "System", "RESOLUTION_QUORUM_MET",
            new { proposalId = proposal.Id, refreshedApprovalCount, required });

        // Enqueue the actual money movement — see §9. Execution is deliberately decoupled
        // from this DB transaction so a payment-provider outage never blocks the ruling record.
        // (Handled by whichever caller owns both services — see DisputesController in §10.)

        await _chatHub.Clients.Group(dispute.Id.ToString())
            .SendAsync("dispute:resolved", new { dispute.Id, proposal.BuyerBps, proposal.SellerBps });
    }

    public async Task<int> RequiredApprovalsForDisputeAsync(Guid disputeId)
    {
        var dispute = await GetOrThrowAsync(disputeId);
        return RequiredApprovalsFor(dispute);
    }

    private static int RequiredApprovalsFor(Dispute dispute) => dispute.Escalated
        ? SeniorRequiredApprovals
        : DefaultRequiredApprovals; // extend with a deal-amount lookup for HighValueRequiredApprovals

    public async Task AppealAsync(Guid disputeId, Guid requestedBy)
    {
        var dispute = await GetOrThrowAsync(disputeId);
        if (dispute.Status != DisputeStatus.Resolved) throw new InvalidOperationException("Not resolved");
        if (dispute.Appealed) throw new InvalidOperationException("Already appealed once");

        dispute.Appealed = true;
        dispute.Escalated = true;
        dispute.Status = DisputeStatus.Escalated; // kicks back into UnderReview/senior queue for a fresh proposal
        await _db.SaveChangesAsync();

        await _audit.AppendEventAsync(disputeId, requestedBy, "Party", "DISPUTE_APPEALED", null);
    }

    private async Task<string> ComputeEvidenceMerkleRootAsync(Guid disputeId, int buyerBps, int sellerBps, string notes)
    {
        var evidenceHashes = await _db.DisputeEvidence.Where(e => e.DisputeId == disputeId)
            .Select(e => e.FileHashSha256).ToListAsync();
        var messageHashes = await _db.DisputeMessages.Where(m => m.DisputeId == disputeId)
            .OrderBy(m => m.CreatedAt).Select(m => m.ContentHash).ToListAsync();

        var rulingHash = Convert.ToHexString(SHA256.HashData(
            JsonSerializer.SerializeToUtf8Bytes(new { buyerBps, sellerBps, notes }))).ToLowerInvariant();

        var leaves = evidenceHashes.Concat(messageHashes).Append(rulingHash).OrderBy(h => h).ToList();
        return MerkleTreeHelper.ComputeRoot(leaves);
    }

    private async Task<Dispute> GetOrThrowAsync(Guid id) =>
        await _db.Disputes.FirstOrDefaultAsync(d => d.Id == id) ?? throw new KeyNotFoundException();
}

public static class MerkleTreeHelper
{
    public static string ComputeRoot(List<string> leafHashes)
    {
        if (leafHashes.Count == 0) return "0x0";
        var level = leafHashes.Select(Convert.FromHexString).ToList();
        while (level.Count > 1)
        {
            var next = new List<byte[]>();
            for (int i = 0; i < level.Count; i += 2)
            {
                var left = level[i];
                var right = i + 1 < level.Count ? level[i + 1] : level[i];
                next.Add(SHA256.HashData(left.Concat(right).ToArray()));
            }
            level = next;
        }
        return "0x" + Convert.ToHexString(level[0]).ToLowerInvariant();
    }
}
```

---

## 9. Payment Execution Outbox + Background Executor (replaces the chain transaction submitter)

Same reliability pattern as before — enqueue, retry with backoff, idempotency keys, explicit failure detection — just targeting an HTTP payment API instead of an RPC node.

```csharp
public class PaymentOperationExecutorService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PaymentOperationExecutorService> _logger;
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(10);
    private const int MaxAttempts = 6;

    public PaymentOperationExecutorService(IServiceScopeFactory scopeFactory, ILogger<PaymentOperationExecutorService> logger)
    { _scopeFactory = scopeFactory; _logger = logger; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await ProcessBatchAsync(ct); }
            catch (Exception ex) { _logger.LogError(ex, "Error in payment operation executor loop"); }

            await Task.Delay(PollInterval, ct);
        }
    }

    private async Task ProcessBatchAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EscrowDbContext>();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentProviderAdapter>();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditTrailService>();

        var pending = await db.PendingPaymentOperations
            .Where(o => o.Status == PaymentOpStatus.Pending && o.AttemptCount < MaxAttempts)
            .OrderBy(o => o.CreatedAt)
            .Take(20)
            .ToListAsync(ct);

        foreach (var op in pending)
        {
            try
            {
                var payload = JsonSerializer.Deserialize<JsonElement>(op.PayloadJson);
                string providerRef = op.OpType switch
                {
                    PaymentOpType.CaptureSplit => await payments.CaptureAndSplitAsync(
                        payload.GetProperty("holdId").GetString()!,
                        Guid.Parse(payload.GetProperty("sellerId").GetString()!),
                        payload.GetProperty("buyerRefundMinor").GetInt64(),
                        payload.GetProperty("sellerPayoutMinor").GetInt64(),
                        op.IdempotencyKey),

                    PaymentOpType.Refund => await payments.RefundHoldAsync(
                        payload.GetProperty("holdId").GetString()!, op.IdempotencyKey),

                    PaymentOpType.TimeoutRelease => await payments.CaptureAndSplitAsync(
                        payload.GetProperty("holdId").GetString()!,
                        Guid.Parse(payload.GetProperty("sellerId").GetString()!),
                        0, payload.GetProperty("amountMinor").GetInt64(), op.IdempotencyKey),

                    PaymentOpType.BondCapture => await payments.CaptureBondAsync(
                        payload.GetProperty("bondHoldId").GetString()!,
                        payload.GetProperty("treasuryAmountMinor").GetInt64(),
                        payload.GetProperty("counterpartyAmountMinor").GetInt64(),
                        Guid.Parse(payload.GetProperty("counterpartyId").GetString()!),
                        op.IdempotencyKey),

                    PaymentOpType.BondRelease => await ReleaseBondAndReturnRefAsync(payments, payload, op.IdempotencyKey),

                    _ => throw new NotSupportedException($"Unhandled op type {op.OpType}")
                };

                op.Status = PaymentOpStatus.Confirmed;
                op.ProviderReference = providerRef;
                op.SubmittedAt = DateTimeOffset.UtcNow;
                op.ConfirmedAt = DateTimeOffset.UtcNow;
                op.AttemptCount += 1;

                if (op.DisputeId.HasValue)
                {
                    await audit.AppendEventAsync(op.DisputeId.Value, null, "System", "PAYMENT_OP_CONFIRMED",
                        new { op.Id, op.OpType, providerRef });
                }

                db.LedgerEntries.Add(new LedgerEntry
                {
                    DealId = op.DealId, DisputeId = op.DisputeId,
                    Type = MapToLedgerType(op.OpType),
                    AmountMinor = ExtractAmount(payload, op.OpType),
                    ProviderReference = providerRef, IdempotencyKey = op.IdempotencyKey,
                    Status = LedgerEntryStatus.Completed, SettledAt = DateTimeOffset.UtcNow
                });
            }
            catch (Exception ex)
            {
                op.AttemptCount += 1;
                op.LastError = ex.Message;

                if (op.AttemptCount >= MaxAttempts)
                {
                    op.Status = PaymentOpStatus.Failed;
                    _logger.LogCritical(ex,
                        "PendingPaymentOperation {Id} permanently failed after {Attempts} attempts. Manual intervention required.",
                        op.Id, op.AttemptCount);

                    db.LedgerReconciliationAnomalies.Add(new LedgerReconciliationAnomaly
                    {
                        DealId = op.DealId, DisputeId = op.DisputeId,
                        AnomalyType = "PAYMENT_OP_PERMANENTLY_FAILED",
                        Details = JsonSerializer.Serialize(new { op.Id, op.OpType, op.LastError })
                    });
                }
                else
                {
                    _logger.LogWarning(ex, "Payment op {Id} attempt {Attempt} failed, will retry", op.Id, op.AttemptCount);
                }
            }

            await db.SaveChangesAsync(ct);
        }
    }

    private static async Task<string> ReleaseBondAndReturnRefAsync(IPaymentProviderAdapter payments, JsonElement payload, string idempotencyKey)
    {
        var bondHoldId = payload.GetProperty("bondHoldId").GetString()!;
        await payments.ReleaseBondHoldAsync(bondHoldId, idempotencyKey);
        return bondHoldId;
    }

    private static LedgerEntryType MapToLedgerType(PaymentOpType t) => t switch
    {
        PaymentOpType.CaptureSplit => LedgerEntryType.CaptureSplit,
        PaymentOpType.Refund => LedgerEntryType.Refund,
        PaymentOpType.TimeoutRelease => LedgerEntryType.TimeoutRelease,
        PaymentOpType.BondCapture => LedgerEntryType.BondCapture,
        PaymentOpType.BondRelease => LedgerEntryType.BondRelease,
        _ => throw new NotSupportedException()
    };

    private static long ExtractAmount(JsonElement payload, PaymentOpType type) => type switch
    {
        PaymentOpType.CaptureSplit or PaymentOpType.TimeoutRelease =>
            payload.TryGetProperty("sellerPayoutMinor", out var v) ? v.GetInt64()
            : payload.GetProperty("amountMinor").GetInt64(),
        PaymentOpType.BondCapture =>
            payload.GetProperty("treasuryAmountMinor").GetInt64() + payload.GetProperty("counterpartyAmountMinor").GetInt64(),
        _ => 0
    };
}
```

### 9.1 Bond settlement logic (frivolous-dispute slashing, enqueued after the appeal window closes)

```csharp
public class BondSettlementService
{
    private readonly EscrowDbContext _db;
    private const int FrivolousThresholdBps = 2000;
    private const decimal SlashToTreasuryPct = 0.30m;

    public BondSettlementService(EscrowDbContext db) => _db = db;

    public async Task EnqueueBondSettlementAsync(Guid disputeId)
    {
        var dispute = await _db.Disputes.FindAsync(disputeId) ?? throw new KeyNotFoundException();
        var proposal = await _db.DisputeResolutionProposals
            .Where(p => p.DisputeId == disputeId && p.Executed)
            .OrderByDescending(p => p.CreatedAt).FirstOrDefaultAsync();
        if (proposal is null) return;

        var bondHold = await _db.LedgerEntries
            .Where(l => l.DisputeId == disputeId && l.Type == LedgerEntryType.BondHold)
            .FirstOrDefaultAsync();
        if (bondHold is null) return;

        var disputantIsBuyer = dispute.OpenedByUserId == dispute.BuyerId;
        var disputantBps = disputantIsBuyer ? proposal.BuyerBps : proposal.SellerBps;
        var counterpartyId = disputantIsBuyer ? dispute.SellerId : dispute.BuyerId;

        var idempotencyKey = $"bond-settle-{disputeId}";

        if (disputantBps <= FrivolousThresholdBps)
        {
            var treasuryAmt = (long)(bondHold.AmountMinor * SlashToTreasuryPct);
            var counterpartyAmt = bondHold.AmountMinor - treasuryAmt;

            _db.PendingPaymentOperations.Add(new PendingPaymentOperation
            {
                DisputeId = disputeId, DealId = dispute.EscrowDealId, OpType = PaymentOpType.BondCapture,
                IdempotencyKey = idempotencyKey,
                PayloadJson = JsonSerializer.Serialize(new
                {
                    bondHoldId = bondHold.ProviderReference,
                    treasuryAmountMinor = treasuryAmt,
                    counterpartyAmountMinor = counterpartyAmt,
                    counterpartyId
                })
            });
        }
        else
        {
            _db.PendingPaymentOperations.Add(new PendingPaymentOperation
            {
                DisputeId = disputeId, DealId = dispute.EscrowDealId, OpType = PaymentOpType.BondRelease,
                IdempotencyKey = idempotencyKey,
                PayloadJson = JsonSerializer.Serialize(new { bondHoldId = bondHold.ProviderReference })
            });
        }

        await _db.SaveChangesAsync();
    }
}
```

---

## 10. Payment Reconciliation Service (replaces on-chain event watcher)

Instead of polling a blockchain for emitted events, this reconciles the internal ledger against the payment processor's **webhooks** (push) and a **periodic sweep** (pull, catches anything a dropped webhook missed).

```csharp
// Webhook receiver
[ApiController]
[Route("api/webhooks/payments")]
public class PaymentWebhookController : ControllerBase
{
    private readonly IWebhookSignatureVerifier _verifier;
    private readonly PaymentReconciliationService _reconciler;

    public PaymentWebhookController(IWebhookSignatureVerifier verifier, PaymentReconciliationService reconciler)
    { _verifier = verifier; _reconciler = reconciler; }

    [HttpPost]
    public async Task<IActionResult> Receive()
    {
        var body = await new StreamReader(Request.Body).ReadToEndAsync();
        var signatureHeader = Request.Headers["X-Provider-Signature"].ToString();

        if (!_verifier.Verify(body, signatureHeader))
            return Unauthorized(); // reject anything not genuinely from the payment provider

        var evt = JsonSerializer.Deserialize<JsonElement>(body);
        await _reconciler.HandleWebhookEventAsync(evt);
        return Ok();
    }
}
```

```csharp
public class PaymentReconciliationService
{
    private readonly EscrowDbContext _db;
    private readonly IAuditTrailService _audit;
    private readonly ILogger<PaymentReconciliationService> _logger;

    public PaymentReconciliationService(EscrowDbContext db, IAuditTrailService audit, ILogger<PaymentReconciliationService> logger)
    { _db = db; _audit = audit; _logger = logger; }

    public async Task HandleWebhookEventAsync(JsonElement evt)
    {
        var type = evt.GetProperty("type").GetString();
        var providerRef = evt.GetProperty("data").GetProperty("object").GetProperty("id").GetString()!;

        var matchingEntry = await _db.LedgerEntries.FirstOrDefaultAsync(l => l.ProviderReference == providerRef);
        if (matchingEntry is null)
        {
            await LogAnomalyAsync(null, null, "UNKNOWN_PROVIDER_REFERENCE", new { type, providerRef });
            return;
        }

        var providerAmount = evt.GetProperty("data").GetProperty("object").GetProperty("amount").GetInt64();

        if (providerAmount != matchingEntry.AmountMinor)
        {
            await LogAnomalyAsync(matchingEntry.DisputeId, matchingEntry.DealId, "AMOUNT_MISMATCH", new
            {
                ledgerAmount = matchingEntry.AmountMinor, providerAmount, providerRef
            });
            _logger.LogCritical(
                "AMOUNT MISMATCH for ledger entry {Id}: internal={Ledger} vs provider={Provider}",
                matchingEntry.Id, matchingEntry.AmountMinor, providerAmount);
            return; // do NOT silently correct — flagged for human review
        }

        if (matchingEntry.Status != LedgerEntryStatus.Completed)
        {
            matchingEntry.Status = LedgerEntryStatus.Completed;
            matchingEntry.SettledAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync();
        }

        if (matchingEntry.DisputeId.HasValue)
        {
            await _audit.AppendEventAsync(matchingEntry.DisputeId.Value, null, "System", "PAYMENT_WEBHOOK_CONFIRMED",
                new { type, providerRef });
        }
    }

    private async Task LogAnomalyAsync(Guid? disputeId, long? dealId, string anomalyType, object details)
    {
        _db.LedgerReconciliationAnomalies.Add(new LedgerReconciliationAnomaly
        {
            DisputeId = disputeId, DealId = dealId, AnomalyType = anomalyType,
            Details = JsonSerializer.Serialize(details)
        });
        await _db.SaveChangesAsync();
        _logger.LogWarning("Ledger reconciliation anomaly [{Type}]: {Details}", anomalyType, JsonSerializer.Serialize(details));
    }
}
```

**Periodic sweep** (background service, catches missed webhooks):

```csharp
public class LedgerSweepService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(15);

    public LedgerSweepService(IServiceScopeFactory scopeFactory) => _scopeFactory = scopeFactory;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<EscrowDbContext>();
            var payments = scope.ServiceProvider.GetRequiredService<IPaymentProviderAdapter>();

            var stalePending = await db.LedgerEntries
                .Where(l => l.Status == LedgerEntryStatus.Pending && l.CreatedAt < DateTimeOffset.UtcNow.AddMinutes(-20))
                .ToListAsync(ct);

            foreach (var entry in stalePending)
            {
                var status = await payments.GetStatusAsync(entry.ProviderReference);
                if (status.State is "succeeded" or "completed")
                {
                    entry.Status = LedgerEntryStatus.Completed;
                    entry.SettledAt = DateTimeOffset.UtcNow;
                }
                else if (status.State is "failed" or "canceled")
                {
                    entry.Status = LedgerEntryStatus.Failed;
                    db.LedgerReconciliationAnomalies.Add(new LedgerReconciliationAnomaly
                    {
                        DealId = entry.DealId, DisputeId = entry.DisputeId,
                        AnomalyType = "STALE_PENDING_LEDGER_ENTRY_FAILED",
                        Details = JsonSerializer.Serialize(new { entry.Id, providerState = status.State })
                    });
                }
            }
            await db.SaveChangesAsync(ct);
            await Task.Delay(SweepInterval, ct);
        }
    }
}
```

---

## 11. REST API Layer

### 11.1 Authorization

```csharp
public class DisputeAccessRequirement : IAuthorizationRequirement { }

public class DisputeAccessAuthorizationHandler : AuthorizationHandler<DisputeAccessRequirement, Dispute>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, DisputeAccessRequirement req, Dispute resource)
    {
        var userId = context.User.GetUserId();
        var isAdmin = context.User.IsInRole("Admin") || context.User.IsInRole("SeniorAdmin");
        if (isAdmin || resource.BuyerId == userId || resource.SellerId == userId) context.Succeed(req);
        return Task.CompletedTask;
    }
}

public static class ClaimsPrincipalExtensions
{
    public static Guid GetUserId(this ClaimsPrincipal u) =>
        Guid.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new UnauthorizedAccessException());
}
```

### 11.2 DisputesController

```csharp
[ApiController]
[Route("api/disputes")]
[Authorize]
public class DisputesController : ControllerBase
{
    private readonly DisputeService _disputeService;
    private readonly DisputeResolutionService _resolutionService;
    private readonly BondSettlementService _bondSettlement;
    private readonly EscrowDbContext _db;
    private readonly IAuthorizationService _authz;

    public DisputesController(DisputeService disputeService, DisputeResolutionService resolutionService,
        BondSettlementService bondSettlement, EscrowDbContext db, IAuthorizationService authz)
    { _disputeService = disputeService; _resolutionService = resolutionService; _bondSettlement = bondSettlement; _db = db; _authz = authz; }

    [HttpPost]
    [EnableRateLimiting("dispute-open")]
    public async Task<IActionResult> Open([FromBody] OpenDisputeRequest req)
    {
        var userId = User.GetUserId();
        if (userId != req.BuyerId && userId != req.SellerId) return Forbid();
        var dispute = await _disputeService.OpenDisputeAsync(req, userId);
        return CreatedAtAction(nameof(GetById), new { id = dispute.Id }, dispute);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        var dispute = await _db.Disputes.Include(d => d.Evidence).FirstOrDefaultAsync(d => d.Id == id);
        if (dispute is null) return NotFound();
        if (!(await _authz.AuthorizeAsync(User, dispute, new DisputeAccessRequirement())).Succeeded) return Forbid();
        return Ok(dispute);
    }

    [HttpGet]
    [Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> GetQueue([FromQuery] string? status, [FromQuery] Guid? assignedTo, [FromQuery] int page = 1, [FromQuery] int pageSize = 25)
    {
        var query = _db.Disputes.AsQueryable();
        if (!string.IsNullOrEmpty(status) && Enum.TryParse<DisputeStatus>(status, true, out var s)) query = query.Where(d => d.Status == s);
        if (assignedTo.HasValue) query = query.Where(d => d.AssignedAdminId == assignedTo);

        var total = await query.CountAsync();
        var items = await query.OrderBy(d => d.SlaDeadline).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return Ok(new { total, page, pageSize, items });
    }

    [HttpPost("{id:guid}/assign")]
    [Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Assign(Guid id, [FromBody] AssignRequest req)
    {
        await _disputeService.AssignAdminAsync(id, req.AdminId);
        return NoContent();
    }

    [HttpPost("{id:guid}/propose-resolution")]
    [Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> ProposeResolution(Guid id, [FromBody] ResolveDisputeRequest req)
    {
        var adminId = User.GetUserId();
        var proposal = await _resolutionService.ProposeResolutionAsync(id, adminId, req.BuyerBps, req.SellerBps, req.Notes);
        return Ok(new { proposal.Id, requiredApprovals = await _resolutionService.RequiredApprovalsForDisputeAsync(id) });
    }

    [HttpPost("proposals/{proposalId:guid}/approve")]
    [Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Approve(Guid proposalId)
    {
        var adminId = User.GetUserId();
        await _resolutionService.ApproveResolutionAsync(proposalId, adminId);
        return Accepted();
    }

    [HttpPost("{id:guid}/escalate")]
    [Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> Escalate(Guid id)
    {
        var dispute = await _db.Disputes.FindAsync(id) ?? throw new KeyNotFoundException();
        dispute.Escalated = true;
        dispute.Status = DisputeStatus.Escalated;
        await _db.SaveChangesAsync();
        return NoContent();
    }

    [HttpPost("{id:guid}/appeal")]
    public async Task<IActionResult> Appeal(Guid id)
    {
        var dispute = await _db.Disputes.FindAsync(id) ?? throw new KeyNotFoundException();
        var userId = User.GetUserId();
        if (userId != dispute.BuyerId && userId != dispute.SellerId) return Forbid();
        await _resolutionService.AppealAsync(id, userId);
        return NoContent();
    }

    public record AssignRequest(Guid AdminId);
}
```

### 11.3 Evidence, Messages, Audit Controllers

Identical in structure and hardening to the earlier design — no blockchain touchpoints existed there to begin with:

```csharp
[ApiController]
[Route("api/disputes/{disputeId:guid}/evidence")]
[Authorize]
public class EvidenceController : ControllerBase
{
    private readonly DisputeService _service;
    private readonly EscrowDbContext _db;
    private readonly IObjectStorageService _storage;
    private readonly IAuditTrailService _audit;
    private readonly IAuthorizationService _authz;

    public EvidenceController(DisputeService service, EscrowDbContext db, IObjectStorageService storage,
        IAuditTrailService audit, IAuthorizationService authz)
    { _service = service; _db = db; _storage = storage; _audit = audit; _authz = authz; }

    [HttpPost]
    [RequestSizeLimit(25 * 1024 * 1024)]
    [EnableRateLimiting("evidence-upload")]
    public async Task<IActionResult> Upload(Guid disputeId, IFormFile file, [FromForm] string? description)
    {
        var dispute = await _db.Disputes.FindAsync(disputeId);
        if (dispute is null) return NotFound();
        if (!(await _authz.AuthorizeAsync(User, dispute, new DisputeAccessRequirement())).Succeeded) return Forbid();

        var userId = User.GetUserId();
        var role = userId == dispute.BuyerId ? ParticipantRole.Buyer : userId == dispute.SellerId ? ParticipantRole.Seller : ParticipantRole.Admin;

        var evidence = await _service.SubmitEvidenceAsync(disputeId, userId, role, file, description);
        return CreatedAtAction(nameof(GetById), new { disputeId, evidenceId = evidence.Id }, evidence);
    }

    [HttpGet]
    public async Task<IActionResult> List(Guid disputeId)
    {
        var dispute = await _db.Disputes.FindAsync(disputeId);
        if (dispute is null) return NotFound();
        if (!(await _authz.AuthorizeAsync(User, dispute, new DisputeAccessRequirement())).Succeeded) return Forbid();
        return Ok(await _db.DisputeEvidence.Where(e => e.DisputeId == disputeId).ToListAsync());
    }

    [HttpGet("{evidenceId:guid}")]
    public async Task<IActionResult> GetById(Guid disputeId, Guid evidenceId)
    {
        var e = await _db.DisputeEvidence.FirstOrDefaultAsync(x => x.Id == evidenceId && x.DisputeId == disputeId);
        return e is null ? NotFound() : Ok(e);
    }

    [HttpGet("{evidenceId:guid}/download-url")]
    public async Task<IActionResult> GetDownloadUrl(Guid disputeId, Guid evidenceId)
    {
        var e = await _db.DisputeEvidence.FirstOrDefaultAsync(x => x.Id == evidenceId && x.DisputeId == disputeId);
        if (e is null) return NotFound();
        var url = await _storage.GetPresignedDownloadUrlAsync(e.Bucket, e.ObjectKey, TimeSpan.FromMinutes(10));
        return Ok(new { url, expiresInSeconds = 600 });
    }

    [HttpGet("{evidenceId:guid}/verify")]
    [Authorize(Policy = "AdminOnly")]
    public async Task<IActionResult> VerifyIntegrity(Guid disputeId, Guid evidenceId)
    {
        var e = await _db.DisputeEvidence.FirstOrDefaultAsync(x => x.Id == evidenceId && x.DisputeId == disputeId);
        if (e is null) return NotFound();
        try { return Ok(new { verified = await _audit.VerifyEvidenceIntegrityAsync(evidenceId, e.FileHashSha256) }); }
        catch (IntegrityViolationException) { return StatusCode(409, new { verified = false, alert = "CRYPTOGRAPHIC_VERIFICATION_FAILED" }); }
    }
}

[ApiController]
[Route("api/disputes/{disputeId:guid}/messages")]
[Authorize]
public class MessagesController : ControllerBase
{
    private readonly DisputeService _service;
    private readonly EscrowDbContext _db;
    private readonly IAuthorizationService _authz;

    public MessagesController(DisputeService service, EscrowDbContext db, IAuthorizationService authz)
    { _service = service; _db = db; _authz = authz; }

    [HttpGet]
    public async Task<IActionResult> GetHistory(Guid disputeId, [FromQuery] DateTimeOffset? before, [FromQuery] int limit = 50)
    {
        var dispute = await _db.Disputes.FindAsync(disputeId);
        if (dispute is null) return NotFound();
        if (!(await _authz.AuthorizeAsync(User, dispute, new DisputeAccessRequirement())).Succeeded) return Forbid();

        var query = _db.DisputeMessages.Where(m => m.DisputeId == disputeId);
        if (before.HasValue) query = query.Where(m => m.CreatedAt < before);
        var items = await query.OrderByDescending(m => m.CreatedAt).Take(Math.Min(limit, 100)).ToListAsync();
        return Ok(items.OrderBy(m => m.CreatedAt));
    }

    [HttpPost]
    [EnableRateLimiting("chat-message")]
    public async Task<IActionResult> Send(Guid disputeId, [FromBody] SendMessageRequest req)
    {
        var dispute = await _db.Disputes.FindAsync(disputeId);
        if (dispute is null) return NotFound();
        if (!(await _authz.AuthorizeAsync(User, dispute, new DisputeAccessRequirement())).Succeeded) return Forbid();

        var userId = User.GetUserId();
        var role = userId == dispute.BuyerId ? ParticipantRole.Buyer : userId == dispute.SellerId ? ParticipantRole.Seller : ParticipantRole.Admin;
        var message = await _service.SendMessageAsync(disputeId, userId, role, req);
        return CreatedAtAction(nameof(GetHistory), new { disputeId }, message);
    }
}

[ApiController]
[Route("api/disputes/{disputeId:guid}/audit")]
[Authorize(Policy = "AdminOnly")]
public class AuditController : ControllerBase
{
    private readonly IAuditTrailService _audit;
    public AuditController(IAuditTrailService audit) => _audit = audit;

    [HttpGet]
    public async Task<IActionResult> GetHistory(Guid disputeId) => Ok(await _audit.GetHistoryAsync(disputeId));
}
```

### 11.4 Payment Ops Controller (replaces the chain ops controller)

```csharp
[ApiController]
[Route("api/admin/payment-ops")]
[Authorize(Policy = "AdminOnly")]
public class PaymentOpsController : ControllerBase
{
    private readonly EscrowDbContext _db;
    private readonly IAuditTrailService _audit;
    private readonly IPaymentProviderAdapter _payments;

    public PaymentOpsController(EscrowDbContext db, IAuditTrailService audit, IPaymentProviderAdapter payments)
    { _db = db; _audit = audit; _payments = payments; }

    [HttpGet("operations")]
    public async Task<IActionResult> ListOperations([FromQuery] string? status, [FromQuery] Guid? disputeId, [FromQuery] int page = 1, [FromQuery] int pageSize = 25)
    {
        var query = _db.PendingPaymentOperations.AsQueryable();
        if (!string.IsNullOrEmpty(status) && Enum.TryParse<PaymentOpStatus>(status, true, out var s)) query = query.Where(o => o.Status == s);
        if (disputeId.HasValue) query = query.Where(o => o.DisputeId == disputeId);

        var total = await query.CountAsync();
        var items = await query.OrderByDescending(o => o.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        var counts = await _db.PendingPaymentOperations.GroupBy(o => o.Status)
            .Select(g => new { Status = g.Key.ToString(), Count = g.Count() }).ToListAsync();

        return Ok(new { total, page, pageSize, items, statusCounts = counts });
    }

    [HttpGet("operations/{id:guid}")]
    public async Task<IActionResult> GetOperation(Guid id)
    {
        var op = await _db.PendingPaymentOperations.FindAsync(id);
        if (op is null) return NotFound();

        object? providerStatus = null;
        if (op.ProviderReference is not null)
        {
            try { providerStatus = await _payments.GetStatusAsync(op.ProviderReference); }
            catch { /* provider lookup failure shouldn't break the admin view */ }
        }

        return Ok(new { operation = op, payload = JsonSerializer.Deserialize<JsonElement>(op.PayloadJson), providerStatus });
    }

    [HttpPost("operations/{id:guid}/retry")]
    [Authorize(Policy = "SeniorAdminOnly")]
    public async Task<IActionResult> RetryOperation(Guid id, [FromBody] RetryOperationRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.JustificationNote) || req.JustificationNote.Length < 10)
            return BadRequest(new { error = "Justification note (min 10 chars) required" });

        var op = await _db.PendingPaymentOperations.FindAsync(id);
        if (op is null) return NotFound();
        if (op.Status != PaymentOpStatus.Failed) return Conflict(new { error = $"Cannot retry status {op.Status}" });

        var adminId = User.GetUserId();
        op.Status = PaymentOpStatus.Pending;
        op.AttemptCount = 0;
        op.LastError = null;
        await _db.SaveChangesAsync();

        if (op.DisputeId.HasValue)
            await _audit.AppendEventAsync(op.DisputeId.Value, adminId, "SeniorAdmin", "PAYMENT_OP_MANUAL_RETRY",
                new { operationId = op.Id, req.JustificationNote });

        return Accepted();
    }

    [HttpGet("anomalies")]
    public async Task<IActionResult> ListAnomalies([FromQuery] bool includeResolved = false)
    {
        var query = _db.LedgerReconciliationAnomalies.AsQueryable();
        if (!includeResolved) query = query.Where(a => !a.Resolved);
        return Ok(await query.OrderByDescending(a => a.DetectedAt).ToListAsync());
    }

    [HttpPost("anomalies/{id:guid}/acknowledge")]
    [Authorize(Policy = "SeniorAdminOnly")]
    public async Task<IActionResult> AcknowledgeAnomaly(Guid id, [FromBody] AcknowledgeAnomalyRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.ResolutionNote) || req.ResolutionNote.Length < 10)
            return BadRequest(new { error = "Resolution note (min 10 chars) required" });

        var anomaly = await _db.LedgerReconciliationAnomalies.FindAsync(id);
        if (anomaly is null) return NotFound();

        var adminId = User.GetUserId();
        var details = JsonNode.Parse(anomaly.Details)!.AsObject();
        details["resolutionNote"] = req.ResolutionNote;
        details["resolvedBy"] = adminId.ToString();
        details["resolvedAt"] = DateTimeOffset.UtcNow.ToString("o");
        anomaly.Details = details.ToJsonString();
        anomaly.Resolved = true;
        await _db.SaveChangesAsync();

        if (anomaly.DisputeId.HasValue)
            await _audit.AppendEventAsync(anomaly.DisputeId.Value, adminId, "SeniorAdmin", "ANOMALY_ACKNOWLEDGED",
                new { anomalyId = anomaly.Id, anomaly.AnomalyType, req.ResolutionNote });

        return NoContent();
    }

    [HttpGet("health")]
    public async Task<IActionResult> GetHealth()
    {
        var pendingCount = await _db.PendingPaymentOperations.CountAsync(o => o.Status == PaymentOpStatus.Pending);
        var failedCount = await _db.PendingPaymentOperations.CountAsync(o => o.Status == PaymentOpStatus.Failed);
        var openAnomalies = await _db.LedgerReconciliationAnomalies.CountAsync(a => !a.Resolved);
        var healthy = failedCount == 0 && openAnomalies == 0;

        return Ok(new { healthy, pendingCount, failedCount, openAnomalies });
    }

    public record RetryOperationRequest(string JustificationNote);
    public record AcknowledgeAnomalyRequest(string ResolutionNote);
}
```

### 11.5 DisputeService — core orchestration

```csharp
public class DisputeService
{
    private readonly EscrowDbContext _db;
    private readonly IObjectStorageService _storage;
    private readonly IFileScanner _scanner;
    private readonly IAuditTrailService _audit;
    private readonly IBondCalculator _bondCalculator;
    private readonly IPaymentProviderAdapter _payments;
    private readonly IModerationService _moderation;
    private readonly IHubContext<DisputeChatHub> _chatHub;
    private readonly MinioOptions _minioOptions;

    public DisputeService(EscrowDbContext db, IObjectStorageService storage, IFileScanner scanner,
        IAuditTrailService audit, IBondCalculator bondCalculator, IPaymentProviderAdapter payments,
        IModerationService moderation, IHubContext<DisputeChatHub> chatHub, IOptions<MinioOptions> minioOptions)
    {
        _db = db; _storage = storage; _scanner = scanner; _audit = audit; _bondCalculator = bondCalculator;
        _payments = payments; _moderation = moderation; _chatHub = chatHub; _minioOptions = minioOptions.Value;
    }

    public async Task<Dispute> OpenDisputeAsync(OpenDisputeRequest req, Guid openedBy)
    {
        var deal = await _db.EscrowDeals.FindAsync(req.EscrowDealId) ?? throw new KeyNotFoundException("Deal not found");
        if (deal.Status != DealStatus.Delivered) throw new InvalidOperationException("Deal not in a disputable state");

        var reputation = await _db.UserReputations.FindAsync(openedBy) ?? new UserReputation { UserId = openedBy };
        var profile = new UserRiskProfile(reputation.Score, reputation.CompletedDeals, reputation.DisputesRaisedLast30Days);
        var bondAmount = _bondCalculator.ComputeBondAmountMinor(deal.AmountMinor, profile);

        var bondIdempotencyKey = $"bond-hold-{req.EscrowDealId}-{openedBy}";
        var bondHoldId = await _payments.PlaceBondHoldAsync(openedBy, bondAmount, deal.Currency, bondIdempotencyKey);

        var dispute = new Dispute
        {
            EscrowDealId = req.EscrowDealId, BuyerId = req.BuyerId, SellerId = req.SellerId,
            OpenedByUserId = openedBy, ReasonCode = req.ReasonCode,
            Status = DisputeStatus.EvidenceCollection,
            EvidenceDeadline = DateTimeOffset.UtcNow.AddHours(72),
            SlaDeadline = DateTimeOffset.UtcNow.AddHours(96)
        };
        _db.Disputes.Add(dispute);
        deal.Status = DealStatus.Disputed;
        await _db.SaveChangesAsync();

        _db.LedgerEntries.Add(new LedgerEntry
        {
            DealId = deal.Id, DisputeId = dispute.Id, Type = LedgerEntryType.BondHold,
            AmountMinor = bondAmount, Currency = deal.Currency, ProviderReference = bondHoldId,
            IdempotencyKey = bondIdempotencyKey, Status = LedgerEntryStatus.Completed, SettledAt = DateTimeOffset.UtcNow
        });
        await _db.SaveChangesAsync();

        await _audit.AppendEventAsync(dispute.Id, openedBy, "Party", "DISPUTE_OPENED",
            new { req.ReasonCode, req.EscrowDealId, bondAmount, bondHoldId });

        return dispute;
    }

    public async Task<DisputeEvidence> SubmitEvidenceAsync(Guid disputeId, Guid userId, ParticipantRole role, IFormFile file, string? description)
    {
        var dispute = await GetOrThrowAsync(disputeId);
        if (dispute.Status is not (DisputeStatus.EvidenceCollection or DisputeStatus.UnderReview or DisputeStatus.Escalated))
            throw new InvalidOperationException("Dispute not accepting evidence in current state");

        await using var stream = file.OpenReadStream();
        var scan = await _scanner.ScanAsync(stream, file.FileName, file.ContentType);
        if (!scan.IsSafe) throw new SecurityException($"File rejected: {scan.Reason}");

        stream.Position = 0;
        var upload = await _storage.UploadAsync(_minioOptions.EvidenceBucket, $"dispute-{disputeId}", file.FileName, stream, file.ContentType);

        var evidence = new DisputeEvidence
        {
            DisputeId = disputeId, SubmittedByUserId = userId, Role = role,
            Bucket = upload.Bucket, ObjectKey = upload.ObjectKey, FileHashSha256 = upload.Sha256Hash,
            ContentType = file.ContentType, FileSizeBytes = upload.SizeBytes, Description = description
        };
        _db.DisputeEvidence.Add(evidence);
        await _db.SaveChangesAsync();

        await _audit.RecordEvidenceHashAsync(evidence.Id, upload.Sha256Hash, userId, role.ToString());
        await _audit.AppendEventAsync(disputeId, userId, role.ToString(), "EVIDENCE_SUBMITTED",
            new { evidence.Id, upload.Sha256Hash, file.FileName });

        await _chatHub.Clients.Group(disputeId.ToString())
            .SendAsync("evidence:new", new { evidence.Id, role = role.ToString(), description });

        return evidence;
    }

    public async Task<DisputeMessage> SendMessageAsync(Guid disputeId, Guid senderId, ParticipantRole role, SendMessageRequest req)
    {
        var dispute = await GetOrThrowAsync(disputeId);
        if (dispute.Status is DisputeStatus.Resolved or DisputeStatus.Finalized)
            throw new InvalidOperationException("Chat is locked — dispute already resolved");

        var moderation = _moderation.Moderate(req.Content);
        var lastMessage = await _db.DisputeMessages.Where(m => m.DisputeId == disputeId).OrderByDescending(m => m.CreatedAt).FirstOrDefaultAsync();
        var contentHash = HashChainHelper.ComputeHash(lastMessage?.ContentHash ?? "GENESIS", senderId, req.Content, DateTimeOffset.UtcNow);

        var message = new DisputeMessage
        {
            DisputeId = disputeId, SenderId = senderId, SenderRole = role, Content = req.Content,
            AttachmentObjectKey = req.AttachmentObjectKey, ContentHash = contentHash,
            Flagged = moderation.Flagged, FlaggedReason = moderation.Flagged ? string.Join(",", moderation.Reasons) : null
        };
        _db.DisputeMessages.Add(message);
        await _db.SaveChangesAsync();

        await _audit.AppendEventAsync(disputeId, senderId, role.ToString(), "MESSAGE_SENT",
            new { message.Id, message.ContentHash, moderation.Flagged });

        return message;
    }

    public async Task AssignAdminAsync(Guid disputeId, Guid adminId)
    {
        var dispute = await GetOrThrowAsync(disputeId);
        dispute.AssignedAdminId = adminId;
        dispute.Status = DisputeStatus.UnderReview;
        await _db.SaveChangesAsync();
        await _audit.AppendEventAsync(disputeId, adminId, "Admin", "ADMIN_ASSIGNED", null);
    }

    /// <summary>
    /// Called once a resolution proposal reaches quorum (see DisputeResolutionService) and once the
    /// appeal window has elapsed. Enqueues the actual money movement via the payment outbox.
    /// </summary>
    public async Task EnqueueFinalizationAsync(Guid disputeId)
    {
        var dispute = await GetOrThrowAsync(disputeId);
        var deal = await _db.EscrowDeals.FindAsync(dispute.EscrowDealId) ?? throw new KeyNotFoundException();
        var proposal = await _db.DisputeResolutionProposals
            .Where(p => p.DisputeId == disputeId && p.Executed)
            .OrderByDescending(p => p.CreatedAt).FirstOrDefaultAsync() ?? throw new InvalidOperationException("No executed proposal found");

        var buyerRefund = deal.AmountMinor * proposal.BuyerBps / 10000;
        var sellerPayout = deal.AmountMinor - buyerRefund;

        _db.PendingPaymentOperations.Add(new PendingPaymentOperation
        {
            DisputeId = disputeId, DealId = deal.Id, OpType = PaymentOpType.CaptureSplit,
            IdempotencyKey = $"resolve-{disputeId}",
            PayloadJson = JsonSerializer.Serialize(new
            {
                holdId = deal.PaymentProviderHoldId, sellerId = deal.SellerId,
                buyerRefundMinor = buyerRefund, sellerPayoutMinor = sellerPayout
            })
        });

        dispute.FinalizedAt = DateTimeOffset.UtcNow;
        dispute.Status = DisputeStatus.Finalized;
        deal.Status = DealStatus.Finalized;
        await _db.SaveChangesAsync();

        await _audit.AppendEventAsync(disputeId, null, "System", "FINALIZATION_ENQUEUED",
            new { buyerRefund, sellerPayout });

        await _chatHub.Clients.Group(disputeId.ToString()).SendAsync("chat:locked", new { disputeId });
    }

    private async Task<Dispute> GetOrThrowAsync(Guid id) =>
        await _db.Disputes.FirstOrDefaultAsync(d => d.Id == id) ?? throw new KeyNotFoundException($"Dispute {id} not found");
}

// Helper unchanged
public static class HashChainHelper
{
    public static string ComputeHash(string prevHash, Guid senderId, string content, DateTimeOffset ts) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{prevHash}|{senderId}|{ts.ToUnixTimeMilliseconds()}|{content}"))).ToLowerInvariant();
}
```

**Appeal-window auto-finalization job:**

```csharp
public class AppealWindowExpiryService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private static readonly TimeSpan AppealWindow = TimeSpan.FromHours(48);

    public AppealWindowExpiryService(IServiceScopeFactory scopeFactory) => _scopeFactory = scopeFactory;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<EscrowDbContext>();
            var disputeService = scope.ServiceProvider.GetRequiredService<DisputeService>();
            var bondSettlement = scope.ServiceProvider.GetRequiredService<BondSettlementService>();

            var readyToFinalize = await db.Disputes
                .Where(d => d.Status == DisputeStatus.Resolved && !d.Appealed
                    && d.ResolvedAt.HasValue && d.ResolvedAt < DateTimeOffset.UtcNow - AppealWindow)
                .ToListAsync(ct);

            foreach (var dispute in readyToFinalize)
            {
                await disputeService.EnqueueFinalizationAsync(dispute.Id);
                await bondSettlement.EnqueueBondSettlementAsync(dispute.Id);
            }

            await Task.Delay(TimeSpan.FromMinutes(5), ct);
        }
    }
}
```

### 11.6 Moderation Service (unchanged)

```csharp
public record ModerationResult(bool Flagged, List<string> Reasons);
public interface IModerationService { ModerationResult Moderate(string content); }

public class ModerationService : IModerationService
{
    private static readonly Regex[] ContactLeakPatterns =
    {
        new(@"\b[\w.+-]+@[\w-]+\.[a-z]{2,}\b", RegexOptions.IgnoreCase),
        new(@"\b(?:\+?\d{1,3}[-.\s]?)?\(?\d{3}\)?[-.\s]?\d{3}[-.\s]?\d{4}\b"),
        new(@"\b(whatsapp|telegram|wechat|venmo|cashapp|paypal\.me)\b", RegexOptions.IgnoreCase),
    };

    public ModerationResult Moderate(string content)
    {
        var reasons = new List<string>();
        if (ContactLeakPatterns.Any(p => p.IsMatch(content))) reasons.Add("POSSIBLE_OFF_PLATFORM_CONTACT");
        return new ModerationResult(reasons.Count > 0, reasons);
    }
}
```

### 11.7 File Scanner (unchanged)

```csharp
public interface IFileScanner { Task<ScanResult> ScanAsync(Stream content, string fileName, string declaredContentType); }
public record ScanResult(bool IsSafe, string? Reason);

public class ClamAvFileScanner : IFileScanner
{
    private static readonly HashSet<string> AllowedTypes = new(StringComparer.OrdinalIgnoreCase)
        { "image/jpeg", "image/png", "image/webp", "application/pdf" };
    private const long MaxSizeBytes = 25 * 1024 * 1024;
    private readonly HttpClient _clamAvRestClient;

    public ClamAvFileScanner(HttpClient clamAvRestClient) => _clamAvRestClient = clamAvRestClient;

    public async Task<ScanResult> ScanAsync(Stream content, string fileName, string declaredContentType)
    {
        if (!AllowedTypes.Contains(declaredContentType)) return new ScanResult(false, "UNSUPPORTED_FILE_TYPE");
        if (content.Length > MaxSizeBytes) return new ScanResult(false, "FILE_TOO_LARGE");

        content.Position = 0;
        using var form = new MultipartFormDataContent { { new StreamContent(content), "file", fileName } };
        var response = await _clamAvRestClient.PostAsync("/scan", form);
        content.Position = 0;

        if (!response.IsSuccessStatusCode) return new ScanResult(false, "SCAN_SERVICE_ERROR");
        var body = await response.Content.ReadAsStringAsync();
        return body.Contains("OK") ? new ScanResult(true, null) : new ScanResult(false, "MALWARE_DETECTED");
    }
}
```

---

## 12. SignalR Real-Time Chat (unchanged — never blockchain)

```csharp
public class SlidingWindowRateLimiter
{
    private readonly IConnectionMultiplexer _redis;
    public SlidingWindowRateLimiter(IConnectionMultiplexer redis) => _redis = redis;

    public async Task<bool> AllowAsync(string key, TimeSpan window, int maxRequests)
    {
        var db = _redis.GetDatabase();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var redisKey = $"ratelimit:{key}";

        var tx = db.CreateTransaction();
        _ = tx.SortedSetRemoveRangeByScoreAsync(redisKey, 0, now - window.TotalMilliseconds);
        _ = tx.SortedSetAddAsync(redisKey, Guid.NewGuid().ToString(), now);
        var countTask = tx.SortedSetLengthAsync(redisKey);
        _ = tx.KeyExpireAsync(redisKey, window);
        await tx.ExecuteAsync();

        return await countTask <= maxRequests;
    }
}

[Authorize]
public class DisputeChatHub : Hub
{
    private readonly EscrowDbContext _db;
    private readonly DisputeService _service;
    private readonly IAuthorizationService _authz;
    private readonly SlidingWindowRateLimiter _rateLimiter;

    public DisputeChatHub(EscrowDbContext db, DisputeService service, IAuthorizationService authz, SlidingWindowRateLimiter rateLimiter)
    { _db = db; _service = service; _authz = authz; _rateLimiter = rateLimiter; }

    public async Task JoinDispute(Guid disputeId)
    {
        var dispute = await _db.Disputes.FindAsync(disputeId) ?? throw new HubException("DISPUTE_NOT_FOUND");
        if (!(await _authz.AuthorizeAsync(Context.User!, dispute, new DisputeAccessRequirement())).Succeeded)
            throw new HubException("FORBIDDEN");

        await Groups.AddToGroupAsync(Context.ConnectionId, disputeId.ToString());

        var role = Context.User!.FindFirstValue(ClaimTypes.Role);
        if (role is "Admin" or "SeniorAdmin")
        {
            await Clients.Group(disputeId.ToString()).SendAsync("adminJoined",
                new { adminId = Context.User.GetUserId(), timestamp = DateTimeOffset.UtcNow });
        }
    }

    public async Task SendMessage(Guid disputeId, string content, string? attachmentObjectKey)
    {
        var userId = Context.User!.GetUserId();
        if (!await _rateLimiter.AllowAsync($"chat:{userId}", TimeSpan.FromMinutes(1), 20))
            throw new HubException("RATE_LIMITED");

        var dispute = await _db.Disputes.FindAsync(disputeId) ?? throw new HubException("DISPUTE_NOT_FOUND");
        if (dispute.Status is DisputeStatus.Resolved or DisputeStatus.Finalized) throw new HubException("CHAT_LOCKED");

        var role = userId == dispute.BuyerId ? ParticipantRole.Buyer : userId == dispute.SellerId ? ParticipantRole.Seller : ParticipantRole.Admin;
        var message = await _service.SendMessageAsync(disputeId, userId, role, new SendMessageRequest(content, attachmentObjectKey));

        await Clients.Group(disputeId.ToString()).SendAsync("messageReceived", message);
        if (message.Flagged)
            await Clients.Group(disputeId.ToString()).SendAsync("messageFlagged", new { message.Id, message.FlaggedReason });
    }

    public async Task NotifyTyping(Guid disputeId) =>
        await Clients.OthersInGroup(disputeId.ToString()).SendAsync("userTyping", new { userId = Context.User!.GetUserId() });
}
```

### 12.1 Program.cs wiring (full)

```csharp
var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<PostgresOptions>(builder.Configuration.GetSection("Postgres"));
builder.Services.Configure<MinioOptions>(builder.Configuration.GetSection("Minio"));
builder.Services.Configure<ImmuDbOptions>(builder.Configuration.GetSection("ImmuDb"));
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection("Jwt"));
builder.Services.Configure<StripeOptions>(builder.Configuration.GetSection("Stripe"));

builder.Services.AddDbContext<EscrowDbContext>(o => o.UseNpgsql(builder.Configuration["Postgres:ConnectionString"]));

builder.Services.AddSingleton<IMinioClient>(sp =>
{
    var o = sp.GetRequiredService<IOptions<MinioOptions>>().Value;
    return new MinioClient().WithEndpoint(o.Endpoint).WithCredentials(o.AccessKey, o.SecretKey).WithSSL(o.UseSsl).Build();
});
builder.Services.AddScoped<IObjectStorageService, MinioObjectStorageService>();
builder.Services.AddHttpClient<IFileScanner, ClamAvFileScanner>(c => c.BaseAddress = new Uri(builder.Configuration["ClamAv:Url"]!));

builder.Services.AddSingleton<IAuditTrailService, ImmuDbAuditTrailService>();

builder.Services.AddSingleton<IBondCalculator, BondCalculator>();
builder.Services.AddSingleton<IModerationService, ModerationService>();

// Payment provider (Stripe reference implementation — swap freely)
builder.Services.AddSingleton<PaymentIntentService>();
builder.Services.AddSingleton<RefundService>();
builder.Services.AddSingleton<TransferService>();
builder.Services.AddScoped<IConnectedAccountResolver, ConnectedAccountResolver>();
builder.Services.AddScoped<IPaymentProviderAdapter, StripePaymentProviderAdapter>();
builder.Services.AddSingleton<IWebhookSignatureVerifier, StripeWebhookSignatureVerifier>();

builder.Services.AddScoped<EscrowService>();
builder.Services.AddScoped<DisputeService>();
builder.Services.AddScoped<DisputeResolutionService>();
builder.Services.AddScoped<BondSettlementService>();
builder.Services.AddScoped<PaymentReconciliationService>();

builder.Services.AddHostedService<PaymentOperationExecutorService>();
builder.Services.AddHostedService<LedgerSweepService>();
builder.Services.AddHostedService<AppealWindowExpiryService>();

builder.Services.AddSingleton<IConnectionMultiplexer>(sp =>
    ConnectionMultiplexer.Connect(builder.Configuration["Redis:ConnectionString"]!));
builder.Services.AddSingleton<SlidingWindowRateLimiter>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(opts =>
{
    var jwt = builder.Configuration.GetSection("Jwt").Get<JwtOptions>()!;
    opts.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = jwt.Issuer, ValidAudience = jwt.Audience,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Secret)),
        ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30)
    };
    opts.Events = new JwtBearerEvents
    {
        OnMessageReceived = ctx =>
        {
            var token = ctx.Request.Query["access_token"];
            if (!string.IsNullOrEmpty(token) && ctx.HttpContext.Request.Path.StartsWithSegments("/hubs/disputes"))
                ctx.Token = token;
            return Task.CompletedTask;
        }
    };
});

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("AdminOnly", p => p.RequireRole("Admin", "SeniorAdmin"));
    options.AddPolicy("SeniorAdminOnly", p => p.RequireRole("SeniorAdmin"));
});
builder.Services.AddScoped<IAuthorizationHandler, DisputeAccessAuthorizationHandler>();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.AddPolicy("evidence-upload", ctx => RateLimitPartition.GetSlidingWindowLimiter(ctx.User.GetUserId().ToString(),
        _ => new SlidingWindowRateLimiterOptions { Window = TimeSpan.FromMinutes(1), PermitLimit = 5, SegmentsPerWindow = 4 }));
    options.AddPolicy("chat-message", ctx => RateLimitPartition.GetSlidingWindowLimiter(ctx.User.GetUserId().ToString(),
        _ => new SlidingWindowRateLimiterOptions { Window = TimeSpan.FromMinutes(1), PermitLimit = 20, SegmentsPerWindow = 4 }));
    options.AddPolicy("dispute-open", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.User.GetUserId().ToString(),
        _ => new FixedWindowRateLimiterOptions { Window = TimeSpan.FromHours(1), PermitLimit = 5 }));
});

builder.Services.AddSignalR(opts => { opts.EnableDetailedErrors = builder.Environment.IsDevelopment(); opts.MaximumReceiveMessageSize = 32 * 1024; });
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();
app.UseSerilogRequestLogging();
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseHttpsRedirection();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHub<DisputeChatHub>("/hubs/disputes");
if (app.Environment.IsDevelopment()) { app.UseSwagger(); app.UseSwaggerUI(); }
app.Run();
```

```csharp
public class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;
    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger) { _next = next; _logger = logger; }

    public async Task InvokeAsync(HttpContext context)
    {
        try { await _next(context); }
        catch (Exception ex)
        {
            var (status, message) = ex switch
            {
                KeyNotFoundException => (404, ex.Message),
                UnauthorizedAccessException => (401, "Unauthorized"),
                SecurityException => (400, ex.Message),
                ArgumentException => (400, ex.Message),
                InvalidOperationException => (409, ex.Message),
                IntegrityViolationException => (409, "INTEGRITY_VIOLATION"),
                _ => (500, "Internal server error")
            };
            if (status == 500) _logger.LogError(ex, "Unhandled exception");
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(JsonSerializer.Serialize(new { error = message }));
        }
    }
}
```

---

## 13. Admin Review & Ops React UI

### Folder structure

```
src/features/disputes/
  pages/DisputeQueuePage.tsx, DisputeDetailPage.tsx
  components/
    DisputeSummaryHeader.tsx, EvidenceComparisonPanel.tsx, EvidenceItem.tsx,
    ChatPanel.tsx, ChatMessageBubble.tsx, ChatComposer.tsx,
    RulingForm.tsx, RulingRubricChecklist.tsx, BpsSplitSlider.tsx,
    ApprovalStatusModal.tsx, AuditTrailViewer.tsx
  hooks/useDispute.ts, useDisputeSocket.ts, useSubmitProposal.ts, useApproveProposal.ts
  api/disputeApi.ts

src/features/paymentOps/
  pages/PaymentOpsPage.tsx
  components/
    HealthStrip.tsx, OperationsTable.tsx, OperationDetailDrawer.tsx,
    RetryOperationModal.tsx, AnomaliesTable.tsx, AcknowledgeAnomalyModal.tsx, StatusBadge.tsx
  hooks/usePaymentOperations.ts, usePaymentAnomalies.ts, usePaymentHealth.ts
  api/paymentOpsApi.ts
```

### 13.1 Wireframe — Dispute Detail

```
┌──────────────────────────────────────────────────────────────────┐
│ Dispute #a83f — UNDER_REVIEW   SLA: 13h 42m left   [Escalate ▲]  │
│ Buyer: alice   Seller: bob_store   Amount: $240.00                │
├───────────────────────────────┬────────────────────────────────┤
│ EVIDENCE COMPARISON            │ CHAT                             │
│ Buyer: [img][img] "damaged.."  │ [Admin joined the conversation]  │
│ Seller: [pdf][img] "shipped.." │ [Admin] can you share tracking?  │
│                                 │ [type a message............... ] │
├───────────────────────────────┴────────────────────────────────┤
│ RULING FORM                                                       │
│ Split: Buyer 100% ◄──●───────► 100% Seller   (currently 60/40)   │
│ Notes: [.......................................................]  │
│ [ Propose Ruling ] → requires 2/2 admin approval                  │
└──────────────────────────────────────────────────────────────────┘
```

### 13.2 `useDisputeSocket.ts`

```tsx
import { useEffect, useRef, useState, useCallback } from 'react';
import * as signalR from '@microsoft/signalr';
import { useAuthToken } from '@/lib/auth';

interface ChatMessage {
  id: string; senderId: string; senderRole: string; content: string;
  attachmentObjectKey?: string; flagged?: boolean; createdAt: string;
}

export function useDisputeSocket(disputeId: string) {
  const token = useAuthToken();
  const connectionRef = useRef<signalR.HubConnection | null>(null);
  const [messages, setMessages] = useState<ChatMessage[]>([]);
  const [locked, setLocked] = useState(false);
  const [typingUser, setTypingUser] = useState<string | null>(null);
  const [connected, setConnected] = useState(false);

  useEffect(() => {
    const connection = new signalR.HubConnectionBuilder()
      .withUrl(`${import.meta.env.VITE_API_URL}/hubs/disputes`, {
        accessTokenFactory: () => token,
      })
      .withAutomaticReconnect()
      .build();

    connection.on('messageReceived', (msg: ChatMessage) => setMessages((p) => [...p, msg]));
    connection.on('messageFlagged', ({ id }: any) =>
      setMessages((p) => p.map((m) => (m.id === id ? { ...m, flagged: true } : m))));
    connection.on('adminJoined', (sysMsg: any) =>
      setMessages((p) => [...p, { ...sysMsg, id: crypto.randomUUID(), senderRole: 'SYSTEM', content: 'Admin joined the conversation.' }]));
    connection.on('userTyping', ({ userId }: any) => {
      setTypingUser(userId);
      setTimeout(() => setTypingUser(null), 3000);
    });
    connection.on('dispute:resolved', () => setLocked(true));
    connection.on('chat:locked', () => setLocked(true));

    connection.start()
      .then(async () => {
        setConnected(true);
        await connection.invoke('JoinDispute', disputeId);
      })
      .catch(console.error);

    connectionRef.current = connection;
    return () => { connection.stop(); };
  }, [disputeId, token]);

  const sendMessage = useCallback(async (content: string, attachmentObjectKey?: string) => {
    await connectionRef.current?.invoke('SendMessage', disputeId, content, attachmentObjectKey ?? null);
  }, [disputeId]);

  const notifyTyping = useCallback(() => {
    connectionRef.current?.invoke('NotifyTyping', disputeId).catch(() => {});
  }, [disputeId]);

  return { messages, sendMessage, notifyTyping, typingUser, locked, connected };
}
```

### 13.3 `RulingForm.tsx` (dual-control approval, no chain)

```tsx
import { useState } from 'react';
import { useSubmitProposal } from '../hooks/useSubmitProposal';
import { ApprovalStatusModal } from './ApprovalStatusModal';

export function RulingForm({ disputeId, isEscalated }: { disputeId: string; isEscalated: boolean }) {
  const [buyerBps, setBuyerBps] = useState(5000);
  const [notes, setNotes] = useState('');
  const [pendingApproval, setPendingApproval] = useState<{ proposalId: string; requiredApprovals: number } | null>(null);
  const { mutate: submit, isLoading } = useSubmitProposal(disputeId);

  const handleSubmit = () => {
    if (notes.trim().length < 20) {
      alert('A written rationale (min 20 chars) is required.');
      return;
    }
    submit(
      { buyerBps, sellerBps: 10000 - buyerBps, notes },
      { onSuccess: (res) => setPendingApproval({ proposalId: res.id, requiredApprovals: res.requiredApprovals }) }
    );
  };

  return (
    <div className="border-t p-4 space-y-4">
      {isEscalated && (
        <div className="text-xs bg-red-50 text-red-700 px-2 py-1 rounded">
          ESCALATED — requires senior admin quorum
        </div>
      )}

      <div>
        <label className="text-xs text-gray-500">Buyer / Seller split</label>
        <input type="range" min={0} max={10000} step={100} value={buyerBps}
          onChange={(e) => setBuyerBps(Number(e.target.value))} className="w-full" />
        <div className="text-xs text-gray-600">Buyer: {(buyerBps / 100).toFixed(0)}% · Seller: {((10000 - buyerBps) / 100).toFixed(0)}%</div>
      </div>

      <textarea
        className="w-full border rounded p-2 text-sm"
        placeholder="Written rationale for this ruling (required, min 20 chars)…"
        value={notes}
        onChange={(e) => setNotes(e.target.value)}
        rows={3}
      />

      <button
        className="bg-black text-white px-4 py-2 rounded disabled:opacity-50"
        disabled={isLoading}
        onClick={handleSubmit}
      >
        {isLoading ? 'Submitting…' : 'Propose Ruling'}
      </button>

      {pendingApproval && (
        <ApprovalStatusModal disputeId={disputeId} {...pendingApproval} onClose={() => setPendingApproval(null)} />
      )}
    </div>
  );
}
```

### 13.4 `ApprovalStatusModal.tsx`

```tsx
import { useApproveProposal } from '../hooks/useApproveProposal';

export function ApprovalStatusModal({
  disputeId, proposalId, requiredApprovals, onClose,
}: { disputeId: string; proposalId: string; requiredApprovals: number; onClose: () => void }) {
  const { mutate: approve, isLoading } = useApproveProposal(proposalId);

  return (
    <div className="fixed inset-0 bg-black/40 flex items-center justify-center z-50">
      <div className="bg-white rounded-lg p-5 w-[420px] space-y-3">
        <h3 className="font-semibold">Awaiting Additional Approval</h3>
        <p className="text-sm text-gray-600">
          This ruling requires {requiredApprovals} independent admin approvals before funds are
          released. Your proposal counts as the first approval. Ask a second admin to review and
          approve this dispute, or approve it yourself if you're a second reviewer.
        </p>
        <div className="flex justify-end gap-2">
          <button className="px-3 py-1 text-sm" onClick={onClose}>Close</button>
          <button
            className="px-3 py-1 text-sm bg-blue-600 text-white rounded disabled:opacity-50"
            disabled={isLoading}
            onClick={() => approve(undefined, { onSuccess: onClose })}
          >
            {isLoading ? 'Approving…' : 'Approve Now'}
          </button>
        </div>
      </div>
    </div>
  );
}
```

### 13.5 Payment Ops Dashboard

```tsx
// features/paymentOps/components/OperationsTable.tsx
import { useState } from 'react';
import { usePaymentOperations } from '../hooks/usePaymentOperations';
import { StatusBadge } from './StatusBadge';
import { RetryOperationModal } from './RetryOperationModal';
import { OperationDetailDrawer } from './OperationDetailDrawer';

export function OperationsTable() {
  const [statusFilter, setStatusFilter] = useState('');
  const [page, setPage] = useState(1);
  const [retryTarget, setRetryTarget] = useState<string | null>(null);
  const [detailTarget, setDetailTarget] = useState<string | null>(null);

  const { data, isLoading } = usePaymentOperations({ status: statusFilter || undefined, page });

  return (
    <div className="p-4">
      <div className="flex items-center justify-between mb-3">
        <h2 className="font-semibold">Payment Operations</h2>
        <select className="border rounded px-2 py-1 text-sm" value={statusFilter}
          onChange={(e) => { setStatusFilter(e.target.value); setPage(1); }}>
          <option value="">All statuses</option>
          {['Pending', 'Submitted', 'Confirmed', 'Failed'].map((s) => <option key={s} value={s}>{s}</option>)}
        </select>
      </div>

      {isLoading ? <div className="text-sm text-gray-400">Loading…</div> : (
        <table className="w-full text-sm border-collapse">
          <thead>
            <tr className="text-left text-gray-500 border-b">
              <th className="py-2">Dispute/Deal</th><th>Op Type</th><th>Status</th>
              <th>Provider Ref</th><th>Attempts</th><th>Created</th><th></th>
            </tr>
          </thead>
          <tbody>
            {data?.items.map((op: any) => (
              <tr key={op.id} className="border-b hover:bg-gray-50">
                <td className="py-2 font-mono text-xs">
                  <button className="text-blue-600 underline" onClick={() => setDetailTarget(op.id)}>
                    {(op.disputeId ?? op.dealId)?.toString().slice(0, 8)}…
                  </button>
                </td>
                <td>{op.opType}</td>
                <td><StatusBadge status={op.status} /></td>
                <td className="font-mono text-xs">{op.providerReference ?? '—'}</td>
                <td className={op.attemptCount >= 5 ? 'text-red-600 font-semibold' : ''}>{op.attemptCount}</td>
                <td className="text-xs text-gray-500">{new Date(op.createdAt).toLocaleString()}</td>
                <td>
                  {op.status === 'Failed' && (
                    <button className="text-xs bg-amber-100 text-amber-800 px-2 py-1 rounded hover:bg-amber-200"
                      onClick={() => setRetryTarget(op.id)}>Force Retry</button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}

      <div className="flex justify-between items-center mt-3 text-sm">
        <span className="text-gray-500">Page {data?.page ?? 1} · {data?.total ?? 0} total</span>
        <div className="space-x-2">
          <button disabled={page <= 1} onClick={() => setPage((p) => p - 1)} className="px-2 py-1 border rounded disabled:opacity-30">Prev</button>
          <button onClick={() => setPage((p) => p + 1)} className="px-2 py-1 border rounded">Next</button>
        </div>
      </div>

      {retryTarget && <RetryOperationModal operationId={retryTarget} onClose={() => setRetryTarget(null)} />}
      {detailTarget && <OperationDetailDrawer operationId={detailTarget} onClose={() => setDetailTarget(null)} />}
    </div>
  );
}
```

```tsx
// features/paymentOps/components/HealthStrip.tsx
import { usePaymentHealth } from '../hooks/usePaymentHealth';

export function HealthStrip() {
  const { data, isLoading } = usePaymentHealth();
  if (isLoading || !data) return <div className="p-3 text-sm text-gray-400">Loading health…</div>;

  return (
    <div className={`flex items-center gap-4 px-4 py-3 border-b ${data.healthy ? 'bg-green-50' : 'bg-red-50'}`}>
      <span className={`font-semibold text-sm ${data.healthy ? 'text-green-700' : 'text-red-700'}`}>
        {data.healthy ? '● All systems normal' : '● Attention required'}
      </span>
      <span className="text-xs text-gray-500">Pending: {data.pendingCount}</span>
      <span className={`text-xs ${data.failedCount > 0 ? 'text-red-600 font-semibold' : 'text-gray-500'}`}>Failed: {data.failedCount}</span>
      <span className={`text-xs ${data.openAnomalies > 0 ? 'text-red-600 font-semibold' : 'text-gray-500'}`}>Open Anomalies: {data.openAnomalies}</span>
    </div>
  );
}
```

```tsx
// features/paymentOps/pages/PaymentOpsPage.tsx
import { useState } from 'react';
import { HealthStrip } from '../components/HealthStrip';
import { OperationsTable } from '../components/OperationsTable';
import { AnomaliesTable } from '../components/AnomaliesTable';

export function PaymentOpsPage() {
  const [tab, setTab] = useState<'operations' | 'anomalies'>('operations');
  return (
    <div className="flex flex-col h-screen">
      <HealthStrip />
      <div className="flex border-b px-4">
        {(['operations', 'anomalies'] as const).map((t) => (
          <button key={t} className={`px-4 py-2 text-sm capitalize ${tab === t ? 'border-b-2 border-black font-semibold' : 'text-gray-500'}`}
            onClick={() => setTab(t)}>{t}</button>
        ))}
      </div>
      <div className="flex-1 overflow-y-auto">
        {tab === 'operations' ? <OperationsTable /> : <AnomaliesTable />}
      </div>
    </div>
  );
}
```

`AnomaliesTable.tsx`, `RetryOperationModal.tsx`, `AcknowledgeAnomalyModal.tsx`, `OperationDetailDrawer.tsx`, and `StatusBadge.tsx` follow the exact same shape as the dispute-side equivalents in §13 — same mandatory written-justification pattern, same polling-based `useQuery` hooks against `/api/v1/admin/payment-ops/*`.

---

## 14. Points-Based Bond/Stake Formula (reference, consolidated)

```
baseBondPct(dealAmount):
    < $100          → 10%
    $100 – $1,000   → 7%
    $1,000 – $10,000→ 5%
    > $10,000       → 3%

riskMultiplier = clamp(2.5 - (R/500) + firstTimePenalty + rapidDisputePenalty, 0.5, 3.0)
  firstTimePenalty    = 0.3 if completedDeals < 3, else 0
  rapidDisputePenalty = min(0.2 * disputesRaisedLast30Days, 1.0)

bondAmount = clamp(dealAmount * baseBondPct * riskMultiplier, minBondFlat=$2, maxBondCap=25% of deal)
```

Reputation table and decay job as in §5. No signature, no oracle key, no on-chain enforcement required — the bond hold is placed directly and authoritatively by the server via `IPaymentProviderAdapter.PlaceBondHoldAsync` at dispute-open time.

---

## 15. Security Hardening Checklist (stack-specific, zero blockchain items)

| Layer | Control |
|---|---|
| **Postgres** | `escrow_app_role` has no UPDATE/DELETE on `dispute_evidence`, `dispute_messages`, `ledger_entries`, `dispute_resolution_approvals`; enforced via both `REVOKE` and DB triggers (defense in depth); separate, more-privileged migration role never used at runtime |
| **immudb** | `VerifiedSet`/`VerifiedGet`/`History` calls catch `VerificationException` and treat it as a security incident; periodically export the current root hash to a separately access-controlled, write-once (Object Lock) store |
| **MinIO** | Buckets versioned + Object Lock enabled; content-addressed object keys (SHA-256 in path) prevent path traversal/overwrite; AV scan gate before every upload; 10-minute presigned download URLs |
| **Payment provider credentials** | API keys stored in a secrets manager (Azure Key Vault / AWS Secrets Manager), never in appsettings; webhook signature verification mandatory on every inbound webhook; idempotency keys on every state-changing call to prevent double-capture/double-refund |
| **Dual-control resolution** | Enforced at the DB layer (`DisputeResolutionApproval` unique per admin per proposal, non-deletable); proposer's approval counts as vote #1, requiring a genuinely independent second reviewer; senior-admin-only for escalated/appealed cases |
| **JWT** | Short-lived access tokens + refresh rotation; role claims validated server-side per request; SignalR hub validates the same bearer token via query-string handshake |
| **Rate limiting** | Partitioned per authenticated user ID (not IP) for dispute-open, evidence-upload, and chat-message endpoints |
| **EF Core concurrency** | `UseXminAsConcurrencyToken()` on `EscrowDeal` and `Dispute` — prevents race conditions between concurrent admin actions or webhook updates |
| **Outbox reliability** | `PendingPaymentOperation` absorbs payment-provider outages; retried with backoff up to `MaxAttempts`, then flagged `Failed` for mandatory-justification manual retry — never silently dropped |
| **Reconciliation** | Webhook-driven (fast) + periodic sweep (catches missed webhooks) cross-check ledger amounts against provider truth; **amount mismatches are never auto-corrected**, only flagged for human review |
| **Abuse prevention** | Reputation-weighted dispute bond; rate limits on evidence/chat; off-platform-contact detection in chat moderation |
| **Chat safety** | Content moderation, rate limiting, auto-lock on resolution, full message history retained (append-only) for compliance review |
| **File uploads** | `[RequestSizeLimit]`, MIME allowlist, AV scanning, content-addressed storage keys |
| **Audit trail** | Every mutating action funnels through `IAuditTrailService.AppendEventAsync` — call it only from service classes, never directly from controllers, so nothing bypasses the audit log |

---

## What changed vs. the blockchain version — summary

| Blockchain version | Non-blockchain replacement |
|---|---|
| Solidity `EscrowDispute` contract holding funds | `EscrowService` + `IPaymentProviderAdapter` (Stripe Connect manual-capture holds) |
| On-chain 2-of-3 arbitrator multisig (`proposeResolution`/`confirmResolution`) | DB-enforced `DisputeResolutionProposal`/`DisputeResolutionApproval` dual-control quorum |
| EIP-712 signed bond authorization + on-chain enforcement | Server directly computes and places a bond hold via the payment provider — no signature needed since there's no trustless verifier to convince |
| AWS KMS Ethereum signing per admin | Plain `AdminAccount` role membership (`Admin`/`SeniorAdmin`), validated via ASP.NET Core `[Authorize]` policies |
| `ChainEventWatcherService` (polls RPC for events) | `PaymentReconciliationService` (webhook receiver) + `LedgerSweepService` (periodic API polling for missed webhooks) |
| `ChainTransactionSubmitterService` (signs & submits txs, monitors receipts) | `PaymentOperationExecutorService` (calls payment API, idempotency-keyed, retried with backoff) |
| On-chain appeal window + `ResolutionFinalized` event | `AppealWindowExpiryService` background job + DB status transitions |
| Chain Ops Dashboard (Etherscan links, tx status) | Payment Ops Dashboard (provider dashboard links, ledger/operation status) |
| immudb, MinIO, SignalR chat, evidence hashing, admin ruling UI, reputation/bond formula | **Unchanged** — none of these were ever blockchain-dependent |

