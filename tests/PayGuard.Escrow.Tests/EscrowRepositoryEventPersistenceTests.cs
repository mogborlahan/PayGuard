using Microsoft.EntityFrameworkCore;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Shared.Enums;

namespace PayGuard.Escrow.Tests;

/// <summary>
/// Regression tests for the aggregate save path. A newly-added TransactionEvent carries
/// a pre-assigned Guid key (BaseEntity.Id = Guid.NewGuid()), so EF Core can mistake it
/// for an existing row and emit UPDATE instead of INSERT — throwing
/// DbUpdateConcurrencyException ("expected 1 row, affected 0"). UpdateAsync must
/// explicitly reconcile child event states so genuinely new events are Added.
/// </summary>
public class EscrowRepositoryEventPersistenceTests
{
    private static EscrowDbContext NewContext() =>
        new(new DbContextOptionsBuilder<EscrowDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options);

    [Fact]
    public async Task Fund_AddsNewEventRow_NotUpdate()
    {
        await using var ctx = NewContext();
        var repo = new EscrowRepository(ctx);

        var txn = new Transaction(Guid.NewGuid(), Guid.NewGuid(), 1000m, "NGN", "regression", 7);
        await repo.AddAsync(txn);

        var loaded = await repo.GetByIdAsync(txn.Id);
        Assert.NotNull(loaded);
        loaded!.MarkFunded();

        // Must NOT throw DbUpdateConcurrencyException; the funded event must be persisted.
        await repo.UpdateAsync(loaded);

        var events = await repo.GetEventsAsync(txn.Id);
        Assert.Equal(2, events.Count); // creation + funded
        Assert.Contains(events, e => e.ToStatus == TransactionStatus.Funded);
        Assert.Equal(TransactionStatus.Funded, loaded.Status);
    }

    [Fact]
    public async Task AddLedgerEntryWithBalance_ComputesRunningBalance()
    {
        await using var ctx = NewContext();
        var repo = new EscrowRepository(ctx);

        var txn = new Transaction(Guid.NewGuid(), Guid.NewGuid(), 1000m, "NGN", "ledger-balance", 7);
        await repo.AddAsync(txn);

        // Funding +1000 → balance 1000
        await repo.AddLedgerEntryWithBalanceAsync(
            txn.Id, LedgerEntryType.Funding, 100000, txn.BuyerId, null, "Buyer funded escrow");

        // Release −net → balance 1000 − net
        await repo.AddLedgerEntryWithBalanceAsync(
            txn.Id, LedgerEntryType.Release, -90000, txn.SellerId, "TFR-X", "Funds released to seller");

        // Fee −fee → balance 1000 − net − fee
        await repo.AddLedgerEntryWithBalanceAsync(
            txn.Id, LedgerEntryType.Fee, -10000, Guid.Empty, "TFR-X", "Platform fee");

        var entries = await repo.GetLedgerEntriesAsync(txn.Id);
        Assert.Equal(3, entries.Count);
        Assert.Equal(100000, entries[0].BalanceKobo);
        Assert.Equal(10000, entries[1].BalanceKobo);
        Assert.Equal(0, entries[2].BalanceKobo);
    }

    [Fact]
    public async Task Cancel_AddsNewEventRow_NotUpdate()
    {
        await using var ctx = NewContext();
        var repo = new EscrowRepository(ctx);

        var txn = new Transaction(Guid.NewGuid(), Guid.NewGuid(), 1000m, "NGN", "regression", 7);
        await repo.AddAsync(txn);

        var loaded = await repo.GetByIdAsync(txn.Id);
        Assert.NotNull(loaded);
        loaded!.MarkCancelled("regression");

        await repo.UpdateAsync(loaded);

        var events = await repo.GetEventsAsync(txn.Id);
        Assert.Equal(2, events.Count); // creation + cancelled
        Assert.Contains(events, e => e.ToStatus == TransactionStatus.Cancelled);
        Assert.Equal(TransactionStatus.Cancelled, loaded.Status);
    }

    [Fact]
    public async Task DetachedRoot_WithExistingAndNewEvents_InsertsNewEvent()
    {
        await using var ctx = NewContext();
        var repo = new EscrowRepository(ctx);

        var txn = new Transaction(Guid.NewGuid(), Guid.NewGuid(), 1000m, "NGN", "regression", 7);
        await repo.AddAsync(txn);

        // Detach the graph AFTER loading so the instance is genuinely detached,
        // then mutate the detached aggregate and save it back.
        var detached = await repo.GetByIdAsync(txn.Id);
        Assert.NotNull(detached);
        ctx.ChangeTracker.Clear();
        detached!.MarkFunded();

        await repo.UpdateAsync(detached); // detached root path → Attach + reconcile

        var events = await repo.GetEventsAsync(txn.Id);
        Assert.Equal(2, events.Count);
        Assert.Contains(events, e => e.ToStatus == TransactionStatus.Funded);
    }
}
