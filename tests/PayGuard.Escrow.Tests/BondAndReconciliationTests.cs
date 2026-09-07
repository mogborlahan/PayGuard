using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;

namespace PayGuard.Escrow.Tests;

/// <summary>
/// Tests for chunk D: bond settlement / frivolous-dispute slashing (spec §9.1) and ledger
/// reconciliation against provider confirmations (spec §10).
/// </summary>
public class BondAndReconciliationTests
{
    private static EscrowDbContext CreateDb()
        => new(new DbContextOptionsBuilder<EscrowDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    // ── Bond settlement (§9.1) ──────────────────────────────────────

    [Fact]
    public async Task EnqueueBondSettlement_FrivolousDisputant_EnqueuesBondCapture()
    {
        var db = CreateDb();
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();
        var disputeId = Guid.NewGuid();

        var txn = await CreateTransactionAsync(db, buyerId, sellerId, "BUY-ACC", "SELL-ACC");
        await db.SaveChangesAsync();

        var service = new BondSettlementService(db, NullLogger<BondSettlementService>.Instance);

        // Disputant is the buyer, and the buyer lost (buyer bps 0 <= 2000 => frivolous).
        await service.EnqueueBondSettlementAsync(
            disputeId, txn.Id, openedByUserId: buyerId,
            executedBuyerBps: 0, executedSellerBps: 10000,
            bondHoldId: "BOND-1", bondAmountMinor: 10_000);

        var op = await db.PendingPaymentOperations.SingleAsync();
        Assert.Equal(PaymentOpType.BondCapture, op.OpType);
        Assert.Equal(disputeId, op.DisputeId);
        Assert.Equal($"bond-settle-{disputeId:N}", op.IdempotencyKey);

        using var doc = JsonDocument.Parse(op.PayloadJson);
        var root = doc.RootElement;
        Assert.Equal("BOND-1", root.GetProperty("bondHoldId").GetString());
        Assert.Equal("SELL-ACC", root.GetProperty("counterpartyAccountToken").GetString());
        Assert.Equal(3_000, root.GetProperty("treasuryAmountMinor").GetInt64());      // 30%
        Assert.Equal(7_000, root.GetProperty("counterpartyAmountMinor").GetInt64());  // 70%
    }

    [Fact]
    public async Task EnqueueBondSettlement_FavourableDisputant_EnqueuesBondRelease()
    {
        var db = CreateDb();
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();
        var disputeId = Guid.NewGuid();

        var txn = await CreateTransactionAsync(db, buyerId, sellerId, "BUY-ACC", "SELL-ACC");
        await db.SaveChangesAsync();

        var service = new BondSettlementService(db, NullLogger<BondSettlementService>.Instance);

        // Disputant is the seller and won (seller bps 10000 > 2000 => release, not slash).
        await service.EnqueueBondSettlementAsync(
            disputeId, txn.Id, openedByUserId: sellerId,
            executedBuyerBps: 0, executedSellerBps: 10000,
            bondHoldId: "BOND-2", bondAmountMinor: 10_000);

        var op = await db.PendingPaymentOperations.SingleAsync();
        Assert.Equal(PaymentOpType.BondRelease, op.OpType);
        using var doc = JsonDocument.Parse(op.PayloadJson);
        Assert.Equal("BOND-2", doc.RootElement.GetProperty("bondHoldId").GetString());
        Assert.Equal(10_000, doc.RootElement.GetProperty("amountMinor").GetInt64());
    }

    [Fact]
    public async Task EnqueueBondSettlement_AlreadyEnqueued_IsIdempotentNoOp()
    {
        var db = CreateDb();
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();
        var disputeId = Guid.NewGuid();

        var txn = await CreateTransactionAsync(db, buyerId, sellerId, "BUY-ACC", "SELL-ACC");
        await db.SaveChangesAsync();

        var service = new BondSettlementService(db, NullLogger<BondSettlementService>.Instance);

        await service.EnqueueBondSettlementAsync(
            disputeId, txn.Id, buyerId, 10000, 0, "BOND-3", 5_000);
        await service.EnqueueBondSettlementAsync(
            disputeId, txn.Id, buyerId, 10000, 0, "BOND-3", 5_000);

        Assert.Equal(1, await db.PendingPaymentOperations.CountAsync());
    }

    [Fact]
    public async Task EnqueueBondSettlement_NoBondHold_IsNoOp()
    {
        var db = CreateDb();
        var service = new BondSettlementService(db, NullLogger<BondSettlementService>.Instance);

        await service.EnqueueBondSettlementAsync(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 10000, 0, "", 0);

        Assert.Equal(0, await db.PendingPaymentOperations.CountAsync());
    }

    // ── Automated bond settlement from the dispute-open bond hold (spec §9.1) ─

    [Fact]
    public async Task EnqueueBondSettlement_FindsConfirmedBondHold_Frivolous_Captures()
    {
        var db = CreateDb();
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();
        var disputeId = Guid.NewGuid();

        var txn = await CreateTransactionAsync(db, buyerId, sellerId, "BUY-ACC", "SELL-ACC");
        AddConfirmedBondHoldOp(db, txn.Id, disputeId, "BOND-AUTO-1", 10_000);
        await db.SaveChangesAsync();

        var service = new BondSettlementService(db, NullLogger<BondSettlementService>.Instance);

        // Buyer opened the dispute and the executed ruling gave them 0 bps → frivolous → capture.
        await service.EnqueueBondSettlementAsync(
            disputeId, txn.Id, openedByUserId: buyerId,
            executedBuyerBps: 0, executedSellerBps: 10000);

        var op = await db.PendingPaymentOperations.SingleAsync(o => o.OpType == PaymentOpType.BondCapture);
        Assert.Equal(disputeId, op.DisputeId);
        using var doc = JsonDocument.Parse(op.PayloadJson);
        var root = doc.RootElement;
        Assert.Equal("BOND-AUTO-1", root.GetProperty("bondHoldId").GetString());
        Assert.Equal("SELL-ACC", root.GetProperty("counterpartyAccountToken").GetString());
        Assert.Equal(3_000, root.GetProperty("treasuryAmountMinor").GetInt64());
        Assert.Equal(7_000, root.GetProperty("counterpartyAmountMinor").GetInt64());
    }

    [Fact]
    public async Task EnqueueBondSettlement_FindsConfirmedBondHold_Favourable_Releases()
    {
        var db = CreateDb();
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();
        var disputeId = Guid.NewGuid();

        var txn = await CreateTransactionAsync(db, buyerId, sellerId, "BUY-ACC", "SELL-ACC");
        AddConfirmedBondHoldOp(db, txn.Id, disputeId, "BOND-AUTO-2", 10_000);
        await db.SaveChangesAsync();

        var service = new BondSettlementService(db, NullLogger<BondSettlementService>.Instance);

        // Seller (disputant) won with full bps → release back.
        await service.EnqueueBondSettlementAsync(
            disputeId, txn.Id, openedByUserId: sellerId,
            executedBuyerBps: 0, executedSellerBps: 10000);

        var op = await db.PendingPaymentOperations.SingleAsync(o => o.OpType == PaymentOpType.BondRelease);
        using var doc = JsonDocument.Parse(op.PayloadJson);
        Assert.Equal("BOND-AUTO-2", doc.RootElement.GetProperty("bondHoldId").GetString());
        Assert.Equal(10_000, doc.RootElement.GetProperty("amountMinor").GetInt64());
    }

    [Fact]
    public async Task EnqueueBondSettlement_ReleaseBondFlag_ReleasesRegardlessOfBps()
    {
        var db = CreateDb();
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();
        var disputeId = Guid.NewGuid();

        var txn = await CreateTransactionAsync(db, buyerId, sellerId, "BUY-ACC", "SELL-ACC");
        AddConfirmedBondHoldOp(db, txn.Id, disputeId, "BOND-AUTO-3", 5_000);
        await db.SaveChangesAsync();

        var service = new BondSettlementService(db, NullLogger<BondSettlementService>.Instance);

        // Dismissal / no-bps outcome: always release, never slash.
        await service.EnqueueBondSettlementAsync(
            disputeId, txn.Id, openedByUserId: buyerId, 0, 0, releaseBond: true);

        var op = await db.PendingPaymentOperations.SingleAsync(o => o.OpType == PaymentOpType.BondRelease);
        using var doc = JsonDocument.Parse(op.PayloadJson);
        Assert.Equal("BOND-AUTO-3", doc.RootElement.GetProperty("bondHoldId").GetString());
        Assert.Equal(5_000, doc.RootElement.GetProperty("amountMinor").GetInt64());
    }

    [Fact]
    public async Task EnqueueBondSettlement_BondHoldStillPending_IsDeferredNoOp()
    {
        var db = CreateDb();
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();
        var disputeId = Guid.NewGuid();

        var txn = await CreateTransactionAsync(db, buyerId, sellerId, "BUY-ACC", "SELL-ACC");
        // Bond hold recorded but still Pending (not yet confirmed by the provider).
        db.PendingPaymentOperations.Add(new PendingPaymentOperation(
            txn.Id, PaymentOpType.BondHold,
            "{\"sourceAccountToken\":\"BUY-ACC\",\"amountMinor\":10000,\"currency\":\"NGN\"}",
            $"bond-hold-{disputeId:N}", disputeId));
        await db.SaveChangesAsync();

        var service = new BondSettlementService(db, NullLogger<BondSettlementService>.Instance);

        await service.EnqueueBondSettlementAsync(
            disputeId, txn.Id, openedByUserId: buyerId, 0, 10000);

        // No capture/release enqueued — the bond has no provider reference to settle against yet.
        Assert.Equal(1, await db.PendingPaymentOperations.CountAsync());
    }

    private static void AddConfirmedBondHoldOp(
        EscrowDbContext db, Guid txnId, Guid disputeId, string providerRef, long amountMinor)
    {
        var op = new PendingPaymentOperation(
            txnId, PaymentOpType.BondHold,
            System.Text.Json.JsonSerializer.Serialize(new
            {
                sourceAccountToken = "BUY-ACC",
                amountMinor,
                currency = "NGN"
            }),
            $"bond-hold-{disputeId:N}", disputeId);
        op.Status = PaymentOpStatus.Confirmed;
        op.ProviderReference = providerRef;
        db.PendingPaymentOperations.Add(op);
    }

    // ── Reconciliation (§10) ────────────────────────────────────────

    [Fact]
    public async Task Reconciliation_UnknownProviderRef_FlagsAnomaly()
    {
        var db = CreateDb();
        var service = new PaymentReconciliationService(db, NullLogger<PaymentReconciliationService>.Instance);

        await service.HandleProviderConfirmationAsync("REF-NOPE", "transfer.success", 10_000);

        var anomaly = await db.LedgerReconciliationAnomalies.SingleAsync();
        Assert.Equal("UNKNOWN_PROVIDER_REFERENCE", anomaly.AnomalyType);
        Assert.Contains("REF-NOPE", anomaly.Details);
    }

    [Fact]
    public async Task Reconciliation_MatchingRefAndAmount_NoAnomaly()
    {
        var db = CreateDb();
        var txnId = Guid.NewGuid();

        db.LedgerEntries.Add(new LedgerEntry(
            txnId, LedgerEntryType.Release, -70_000, -70_000, Guid.Empty,
            externalReference: "REF-OK", reason: "release", idempotencyKey: "k1"));
        await db.SaveChangesAsync();

        var service = new PaymentReconciliationService(db, NullLogger<PaymentReconciliationService>.Instance);
        await service.HandleProviderConfirmationAsync("REF-OK", "transfer.success", 70_000);

        Assert.Equal(0, await db.LedgerReconciliationAnomalies.CountAsync());
    }

    [Fact]
    public async Task Reconciliation_AmountMismatch_FlagsAnomaly_AndDoesNotCorrect()
    {
        var db = CreateDb();
        var txnId = Guid.NewGuid();

        db.LedgerEntries.Add(new LedgerEntry(
            txnId, LedgerEntryType.Release, -70_000, -70_000, Guid.Empty,
            externalReference: "REF-MIS", reason: "release", idempotencyKey: "k2"));
        await db.SaveChangesAsync();

        var service = new PaymentReconciliationService(db, NullLogger<PaymentReconciliationService>.Instance);
        await service.HandleProviderConfirmationAsync("REF-MIS", "transfer.success", 71_000);

        var anomaly = await db.LedgerReconciliationAnomalies.SingleAsync();
        Assert.Equal("AMOUNT_MISMATCH", anomaly.AnomalyType);

        // The ledger entry is untouched — never auto-corrected.
        var entry = await db.LedgerEntries.SingleAsync();
        Assert.Equal(-70_000, entry.AmountKobo);
    }

    [Fact]
    public async Task Reconciliation_ReusedCaptureReference_IsDetected()
    {
        var db = CreateDb();
        var txnId = Guid.NewGuid();

        db.LedgerEntries.Add(new LedgerEntry(
            txnId, LedgerEntryType.CaptureSplit, -50_000, -50_000, Guid.Empty,
            externalReference: "REF-CAP", reason: "split", idempotencyKey: "k3"));
        await db.SaveChangesAsync();

        var service = new PaymentReconciliationService(db, NullLogger<PaymentReconciliationService>.Instance);
        Assert.True(await service.IsProviderCaptureReusedAsync("REF-CAP"));
        Assert.False(await service.IsProviderCaptureReusedAsync("REF-NOTHING"));
    }

    private static Task<PayGuard.Escrow.Domain.Transaction> CreateTransactionAsync(
        EscrowDbContext db, Guid buyerId, Guid sellerId, string buyerToken, string sellerToken)
    {
        var txn = new PayGuard.Escrow.Domain.Transaction(buyerId, sellerId, 1_000m, "NGN", "Test", 7);
        txn.AttachEscrowHold("HOLD-TEST", buyerToken, sellerToken);
        db.Transactions.Add(txn);
        return Task.FromResult(txn);
    }
}
