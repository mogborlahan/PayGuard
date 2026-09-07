using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Escrow.Tests;

/// <summary>
/// Tests for the payment outbox executor (B3): a PendingPaymentOperation is polled, executed
/// against a hold-capable adapter, confirmed, and mirrored as an append-only ledger entry.
/// Replaces the old inline chain-transaction submitter.
/// </summary>
public class PaymentOperationExecutorTests
{
    private sealed class Scope
    {
        public required EscrowDbContext Db { get; init; }
        public required MockEscrowHoldAdapter Adapter { get; init; }
        public required PaymentOperationExecutorService Executor { get; init; }
    }

    private static Scope CreateScope()
    {
        var db = new EscrowDbContext(
            new DbContextOptionsBuilder<EscrowDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);

        var adapter = new MockEscrowHoldAdapter(NullLogger<MockEscrowHoldAdapter>.Instance);

        var services = new ServiceCollection();
        services.AddSingleton(db);
        services.AddSingleton<EscrowRepository>(new EscrowRepository(db));
        services.AddSingleton<IHoldCapablePaymentProviderAdapter>(adapter);
        var provider = services.BuildServiceProvider();

        var executor = new PaymentOperationExecutorService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<PaymentOperationExecutorService>.Instance);

        return new Scope { Db = db, Adapter = adapter, Executor = executor };
    }

    [Fact]
    public async Task ProcessBatch_ConfirmsCaptureSplit_AndWritesLedgerEntry()
    {
        var scope = CreateScope();

        var txnId = Guid.NewGuid();
        var disputeId = Guid.NewGuid();
        const long heldMinor = 100_000;   // NGN 1,000.00
        const long buyerRefund = 30_000;  // 30%
        const long sellerPayout = 70_000; // 70%

        // Seed the escrow hold in the mock-ledger so the split has funds to dispose of.
        var hold = await scope.Adapter.PlaceHoldAsync("buyer-acc", heldMinor, "NGN", "seed-hold");

        var op = new PendingPaymentOperation(
            txnId, PaymentOpType.CaptureSplit,
            JsonSerializer.Serialize(new
            {
                holdId = hold.HoldId,
                sellerAccountToken = "seller-acc",
                buyerRefundMinor = buyerRefund,
                sellerPayoutMinor = sellerPayout
            }),
            "opn-key-1", disputeId);

        scope.Db.PendingPaymentOperations.Add(op);
        await scope.Db.SaveChangesAsync();

        await InvokeProcessBatchAsync(scope.Executor);

        var persisted = await scope.Db.PendingPaymentOperations.SingleAsync();
        Assert.Equal(PaymentOpStatus.Confirmed, persisted.Status);
        Assert.NotNull(persisted.ProviderReference);
        Assert.StartsWith("MOCKCS-", persisted.ProviderReference);
        Assert.Equal(1, persisted.AttemptCount);
        Assert.NotNull(persisted.ConfirmedAt);

        var entries = await scope.Db.LedgerEntries.OrderBy(e => e.CreatedAt).ToListAsync();
        Assert.Equal(2, entries.Count);

        // Seller payout leg.
        Assert.Equal(LedgerEntryType.CaptureSplit, entries[0].EntryType);
        Assert.Equal(-sellerPayout, entries[0].AmountKobo);
        Assert.Equal($"{persisted.IdempotencyKey}:seller", entries[0].IdempotencyKey);

        // Buyer refund leg — a variable-percentage split records BOTH legs so the full held escrow
        // is disposed and the running balance reconciles toward zero.
        Assert.Equal(LedgerEntryType.Refund, entries[1].EntryType);
        Assert.Equal(-buyerRefund, entries[1].AmountKobo);
        Assert.Equal($"{persisted.IdempotencyKey}:buyer", entries[1].IdempotencyKey);

        // Running balance reflects the full two-legged disposition of the held amount.
        Assert.Equal(-(buyerRefund + sellerPayout), entries[1].BalanceKobo);
    }

    [Fact]
    public async Task ProcessBatch_ProviderRejects_RetriesRemainingPending()
    {
        var scope = CreateScope();

        // No hold is placed, so the provider rejects the split — but the op must remain Pending
        // for a later retry, not be silently dropped or prematurely failed.
        var op = new PendingPaymentOperation(
            Guid.NewGuid(), PaymentOpType.CaptureSplit,
            JsonSerializer.Serialize(new
            {
                holdId = "HOLD-UNKNOWN",
                sellerAccountToken = "seller-acc",
                buyerRefundMinor = 50_000,
                sellerPayoutMinor = 50_000
            }),
            "opn-key-2");

        scope.Db.PendingPaymentOperations.Add(op);
        await scope.Db.SaveChangesAsync();

        await InvokeProcessBatchAsync(scope.Executor);

        var persisted = await scope.Db.PendingPaymentOperations.SingleAsync();
        Assert.Equal(PaymentOpStatus.Pending, persisted.Status);
        Assert.Equal(1, persisted.AttemptCount);
        Assert.NotNull(persisted.LastError);
        Assert.Empty(scope.Db.LedgerEntries);
    }

    /// <summary>
    /// Drives the executor's core pass without starting the infinite ExecuteAsync loop.
    /// </summary>
    private static Task InvokeProcessBatchAsync(PaymentOperationExecutorService service)
    {
        var method = typeof(PaymentOperationExecutorService).GetMethod(
            "ProcessBatchAsync",
            BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(method);

        return (Task)method.Invoke(service, new object[] { CancellationToken.None })!;
    }
}
