using Microsoft.EntityFrameworkCore;
using PayGuard.Payments.Domain;
using PayGuard.Payments.Infrastructure;

namespace PayGuard.Web.Tests.RepositoryTests;

public class PaymentRepositoryTests
{
    private static PaymentDbContext CreateDbContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<PaymentDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;
        return new PaymentDbContext(options);
    }

    [Fact]
    public async Task AddAsync_PersistsPayment()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new PaymentRepository(ctx);
        var payment = new Payment(Guid.NewGuid(), Guid.NewGuid(), 500m, "NGN", "buyer@test.com");

        await repo.AddAsync(payment);

        var saved = await ctx.Payments.FindAsync(payment.Id);
        Assert.NotNull(saved);
        Assert.Equal(500m, saved!.Amount);
        Assert.Equal(PaymentStatus.Pending, saved.Status);
    }

    [Fact]
    public async Task GetByTransactionAsync_ReturnsPayment()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new PaymentRepository(ctx);
        var txId = Guid.NewGuid();
        var payment = new Payment(txId, Guid.NewGuid(), 1000m, "NGN", "buyer@test.com");
        ctx.Payments.Add(payment);
        await ctx.SaveChangesAsync();

        var result = await repo.GetByTransactionAsync(txId);

        Assert.NotNull(result);
        Assert.Equal(txId, result!.TransactionId);
    }

    [Fact]
    public async Task GetByTransactionAsync_ReturnsNull_WhenNotFound()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new PaymentRepository(ctx);

        var result = await repo.GetByTransactionAsync(Guid.NewGuid());

        Assert.Null(result);
    }

    [Fact]
    public async Task GetByReferenceAsync_ReturnsPayment()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new PaymentRepository(ctx);
        var payment = new Payment(Guid.NewGuid(), Guid.NewGuid(), 500m, "NGN", "buyer@test.com");
        payment.Initialize("PAYSTACK_REF_123", "access_code", "https://auth.url");
        ctx.Payments.Add(payment);
        await ctx.SaveChangesAsync();

        var result = await repo.GetByReferenceAsync("PAYSTACK_REF_123");

        Assert.NotNull(result);
        Assert.Equal("PAYSTACK_REF_123", result!.PaystackReference);
    }

    [Fact]
    public async Task GetAllAsync_SupportsPagination()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new PaymentRepository(ctx);

        for (int i = 0; i < 5; i++)
            ctx.Payments.Add(new Payment(Guid.NewGuid(), Guid.NewGuid(), 100m, "NGN", $"buyer{i}@test.com"));

        await ctx.SaveChangesAsync();

        var page1 = await repo.GetAllAsync(0, 2, null, null);
        Assert.Equal(2, page1.Count);

        var page3 = await repo.GetAllAsync(4, 2, null, null);
        Assert.Single(page3);
    }

    [Fact]
    public async Task Update_SavesChanges()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new PaymentRepository(ctx);
        var payment = new Payment(Guid.NewGuid(), Guid.NewGuid(), 500m, "NGN", "buyer@test.com");
        ctx.Payments.Add(payment);
        await ctx.SaveChangesAsync();

        payment.MarkSuccess();
        await ctx.SaveChangesAsync();

        var updated = await repo.GetByIdAsync(payment.Id);
        Assert.NotNull(updated);
        Assert.Equal(PaymentStatus.Success, updated!.Status);
        Assert.NotNull(updated.PaidAt);
    }
}
