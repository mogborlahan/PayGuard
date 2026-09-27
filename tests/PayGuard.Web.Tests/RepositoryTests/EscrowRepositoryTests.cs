using Microsoft.EntityFrameworkCore;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Shared.Enums;

namespace PayGuard.Web.Tests.RepositoryTests;

public class EscrowRepositoryTests
{
    private static EscrowDbContext CreateDbContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<EscrowDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;
        return new EscrowDbContext(options);
    }

    [Fact]
    public async Task AddAsync_PersistsTransaction()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new EscrowRepository(ctx);
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();
        var tx = new Transaction(buyerId, sellerId, 500m, "NGN", "Test item", 7);

        await repo.AddAsync(tx);

        var saved = await ctx.Transactions.FindAsync(tx.Id);
        Assert.NotNull(saved);
        Assert.Equal(500m, saved!.Amount);
        Assert.Equal("NGN", saved.Currency);
        Assert.Equal(TransactionStatus.AwaitingFunding, saved.Status);
        Assert.Single(saved.Events);
    }

    [Fact]
    public async Task GetByIdAsync_ReturnsNull_WhenNotFound()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new EscrowRepository(ctx);

        var result = await repo.GetByIdAsync(Guid.NewGuid());

        Assert.Null(result);
    }

    [Fact]
    public async Task GetByIdAsync_ReturnsTransactionWithEvents()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new EscrowRepository(ctx);
        var tx = new Transaction(Guid.NewGuid(), Guid.NewGuid(), 1000m, "NGN", "Test", 7);
        tx.MarkFunded();
        await repo.AddAsync(tx);

        var result = await repo.GetByIdAsync(tx.Id);

        Assert.NotNull(result);
        Assert.Equal(1000m, result!.Amount);
        Assert.Equal(TransactionStatus.Funded, result.Status);
        Assert.Equal(2, result.Events.Count);
    }

    [Fact]
    public async Task GetByUserAsync_ReturnsMatchingTransactions()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new EscrowRepository(ctx);
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();

        for (int i = 0; i < 3; i++)
            await repo.AddAsync(new Transaction(buyerId, sellerId, 100m * (i + 1), "NGN", $"Item {i}", 7));

        await repo.AddAsync(new Transaction(Guid.NewGuid(), Guid.NewGuid(), 200m, "NGN", "Other", 7));

        var results = await repo.GetByUserAsync(buyerId);

        Assert.Equal(3, results.Count);
        Assert.All(results, t => Assert.Equal(buyerId, t.BuyerId));
    }

    [Fact]
    public async Task GetAllAsync_SupportsPagination()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new EscrowRepository(ctx);

        for (int i = 0; i < 10; i++)
            await repo.AddAsync(new Transaction(Guid.NewGuid(), Guid.NewGuid(), 100m, "NGN", $"Item {i}", 7));

        var page1 = await repo.GetAllAsync(0, 3, null, null);
        Assert.Equal(3, page1.Count);

        var page2 = await repo.GetAllAsync(3, 3, null, null);
        Assert.Equal(3, page2.Count);

        var page4 = await repo.GetAllAsync(9, 3, null, null);
        Assert.Single(page4);
    }

    [Fact]
    public async Task GetAllAsync_FiltersByStatus()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new EscrowRepository(ctx);
        var buyerId = Guid.NewGuid();

        var funded = new Transaction(buyerId, Guid.NewGuid(), 100m, "NGN", "Funded", 7);
        funded.MarkFunded();
        await repo.AddAsync(funded);

        await repo.AddAsync(new Transaction(buyerId, Guid.NewGuid(), 200m, "NGN", "Awaiting", 7));

        var fundedResults = await repo.GetAllAsync(0, 10, TransactionStatus.Funded, null);
        Assert.Single(fundedResults);

        var awaitingResults = await repo.GetAllAsync(0, 10, TransactionStatus.AwaitingFunding, null);
        Assert.Single(awaitingResults);
    }

    [Fact]
    public async Task UpdateAsync_PersistsAggregateChanges()
    {
        // Formerly skipped: "EF Core InMemory provider limitation: Update() on tracked
        // entities with navigation property changes throws DbUpdateConcurrencyException".
        // UpdateAsync has since been hardened to reconcile child-event states against the
        // database (forcing not-yet-persisted events to Added), which is exactly the fix
        // for that failure — so the skip is obsolete and this now asserts the behavior.
        var dbName = Guid.NewGuid().ToString();
        using var ctx = CreateDbContext(dbName);
        var repo = new EscrowRepository(ctx);
        var tx = new Transaction(Guid.NewGuid(), Guid.NewGuid(), 750m, "NGN", "Update test", 7);
        await repo.AddAsync(tx);

        // Mutate the aggregate: status change + a new TransactionEvent navigation.
        tx.MarkFunded();
        await repo.UpdateAsync(tx);

        // Fresh context on the SAME store proves persistence, not just the tracking graph.
        using var verify = CreateDbContext(dbName);
        var reloaded = await new EscrowRepository(verify).GetByIdAsync(tx.Id);
        Assert.NotNull(reloaded);
        Assert.Equal(TransactionStatus.Funded, reloaded!.Status);
        Assert.Equal(2, reloaded.Events.Count); // Created + Funded
    }

    [Fact]
    public async Task GetByReferenceAsync_ReturnsTransaction()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new EscrowRepository(ctx);
        var tx = new Transaction(Guid.NewGuid(), Guid.NewGuid(), 500m, "NGN", "Test", 7);
        await repo.AddAsync(tx);

        var result = await repo.GetByReferenceAsync(tx.Reference);

        Assert.NotNull(result);
        Assert.Equal(tx.Id, result!.Id);
    }
}
