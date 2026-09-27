using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;
using System.Reflection;

namespace PayGuard.Escrow.Tests;

/// <summary>
/// Regression tests for the auto-cancel sweep's event publishing. Auto-cancels bypass the
/// controller (which cancels the linked payment link directly), so the sweep must publish a
/// <c>transaction.cancelled</c> event for the Web host's TransactionCancelledLinkConsumer
/// to keep link bookkeeping in sync. A silent sweep would leave a cancelled transaction's
/// payment link live (the lazy link guard would still block it, but the seller's link list
/// would show it as payable).
/// </summary>
public class TransactionAutoCancelServiceTests
{
    private sealed class FakeEventBus : IEventBus
    {
        public List<object> Published { get; } = new();

        public Task PublishAsync<T>(T @event, CancellationToken cancellationToken = default) where T : class
        {
            Published.Add(@event);
            return Task.CompletedTask;
        }
    }

    private static (TransactionAutoCancelService Service, FakeEventBus Bus) CreateService(
        params Transaction[] transactions)
    {
        var ctx = new EscrowDbContext(
            new DbContextOptionsBuilder<EscrowDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .Options);

        var repo = new EscrowRepository(ctx);
        foreach (var transaction in transactions)
            repo.AddAsync(transaction).GetAwaiter().GetResult();

        var services = new ServiceCollection();
        services.AddSingleton(repo);
        // The service resolves IEventBus from the scope it creates (it is scoped in
        // production: OutboxEventBus shares the scope's DbContext for the outbox).
        services.AddSingleton<IEventBus>(new FakeEventBus());
        var provider = services.BuildServiceProvider();

        var service = new TransactionAutoCancelService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<TransactionAutoCancelService>.Instance);

        var bus = (FakeEventBus)provider.GetRequiredService<IEventBus>();
        return (service, bus);
    }

    [Fact]
    public async Task AutoCancel_PublishesCancelledEvent_ForExpiredTransaction()
    {
        // TimelineDays = 0 → CreatedAt.AddDays(0) <= now, so the transaction is immediately
        // expired and the sweep must pick it up on its first run.
        var (service, bus) = CreateService(
            new Transaction(Guid.NewGuid(), Guid.NewGuid(), 1000m, "NGN", "expired", 0));

        await InvokeSweepAsync(service);

        var evt = Assert.Single(bus.Published.OfType<TransactionEventMessage>());
        Assert.Equal("cancelled", evt.EventType);
        Assert.Equal(TransactionStatus.Cancelled.ToString(), evt.ToStatus);
        Assert.Equal("AwaitingFunding", evt.FromStatus);
        Assert.Equal("NGN", evt.Currency);
    }

    [Fact]
    public async Task AutoCancel_NoExpiredTransactions_DoesNotPublish()
    {
        // TimelineDays = 30 → far from expiry; the sweep must be a no-op.
        var (service, bus) = CreateService(
            new Transaction(Guid.NewGuid(), Guid.NewGuid(), 1000m, "NGN", "fresh", 30));

        await InvokeSweepAsync(service);

        Assert.Empty(bus.Published);
    }

    [Fact]
    public async Task AutoCancel_PublishesEventWithTransactionId_OfCancelledTransaction()
    {
        var txn = new Transaction(Guid.NewGuid(), Guid.NewGuid(), 5000m, "NGN", "tracked", 0);
        var (service, bus) = CreateService(txn);

        await InvokeSweepAsync(service);

        var evt = Assert.Single(bus.Published.OfType<TransactionEventMessage>());
        Assert.Equal(txn.Id, evt.TransactionId);
        Assert.Equal(txn.Reference, evt.Reference);
    }

    /// <summary>
    /// Drives the background sweep's core pass without starting the infinite ExecuteAsync loop.
    /// </summary>
    private static Task InvokeSweepAsync(TransactionAutoCancelService service)
    {
        var method = typeof(TransactionAutoCancelService).GetMethod(
            "ProcessExpiredTransactionsAsync",
            BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(method);

        var task = (Task)method.Invoke(service, new object[] { CancellationToken.None })!;
        return task;
    }
}
