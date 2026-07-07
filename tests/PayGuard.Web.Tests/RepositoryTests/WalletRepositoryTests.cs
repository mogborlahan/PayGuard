using Microsoft.EntityFrameworkCore;
using PayGuard.Shared.Enums;
using PayGuard.Wallet.Domain;
using PayGuard.Wallet.Infrastructure;

namespace PayGuard.Web.Tests.RepositoryTests;

public class WalletRepositoryTests
{
    private static WalletDbContext CreateDbContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<WalletDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;
        return new WalletDbContext(options);
    }

    [Fact]
    public async Task GetByUserIdAsync_ReturnsWallet_WhenExists()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new WalletRepository(ctx);
        var userId = Guid.NewGuid();
        ctx.Wallets.Add(new PayGuard.Wallet.Domain.Wallet(userId, "NGN"));
        await ctx.SaveChangesAsync();

        var result = await repo.GetByUserIdAsync(userId);

        Assert.NotNull(result);
        Assert.Equal(userId, result!.UserId);
        Assert.Equal(0m, result.Balance);
        Assert.Equal("NGN", result.Currency);
        Assert.Equal(WalletStatus.Active, result.Status);
    }

    [Fact]
    public async Task GetByUserIdAsync_ReturnsNull_WhenNotFound()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new WalletRepository(ctx);

        var result = await repo.GetByUserIdAsync(Guid.NewGuid());

        Assert.Null(result);
    }

    [Fact]
    public async Task AddAsync_PersistsWallet()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new WalletRepository(ctx);
        var userId = Guid.NewGuid();
        var wallet = new PayGuard.Wallet.Domain.Wallet(userId, "NGN");

        await repo.AddAsync(wallet);

        var saved = await ctx.Wallets.FindAsync(wallet.Id);
        Assert.NotNull(saved);
        Assert.Equal(userId, saved!.UserId);
    }

    [Fact]
    public async Task Update_SavesChanges()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new WalletRepository(ctx);
        var userId = Guid.NewGuid();
        var wallet = new PayGuard.Wallet.Domain.Wallet(userId, "NGN");
        ctx.Wallets.Add(wallet);
        await ctx.SaveChangesAsync();

        wallet.Credit(500m, "REF001", "Test credit");
        await repo.UpdateAsync(wallet);

        var updated = await repo.GetByUserIdAsync(userId);
        Assert.NotNull(updated);
        Assert.Equal(500m, updated!.Balance);
        Assert.Single(updated.Transactions);
    }

    [Fact]
    public async Task GetTransactionsAsync_ReturnsPaginatedHistory()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new WalletRepository(ctx);
        var userId = Guid.NewGuid();
        var wallet = new PayGuard.Wallet.Domain.Wallet(userId, "NGN");
        ctx.Wallets.Add(wallet);

        for (int i = 0; i < 5; i++)
            wallet.Credit(100m * (i + 1), $"REF-{i}", $"Credit {i}");

        await ctx.SaveChangesAsync();

        var page1 = await repo.GetTransactionsAsync(wallet.Id, 0, 2);
        Assert.Equal(2, page1.Count);

        var page3 = await repo.GetTransactionsAsync(wallet.Id, 4, 2);
        Assert.Single(page3);
    }
}
