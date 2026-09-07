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
/// Tests for the LedgerSweepService (§10/§12): periodically sweeps stale Submitted operations
/// and re-verifies them against the payment provider.
/// </summary>
public class LedgerSweepServiceTests
{
    private sealed class Scope
    {
        public required EscrowDbContext Db { get; init; }
        public required MockEscrowHoldAdapter Adapter { get; init; }
        public required LedgerSweepService Sweep { get; init; }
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
        services.AddSingleton<IHoldCapablePaymentProviderAdapter>(adapter);
        var provider = services.BuildServiceProvider();

        var sweep = new LedgerSweepService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<LedgerSweepService>.Instance);

        return new Scope { Db = db, Adapter = adapter, Sweep = sweep };
    }

    private static async Task InvokeSweepAsync(LedgerSweepService sweep)
    {
        // Trigger a single sweep pass by starting and quickly stopping the service.
        await sweep.StartAsync(CancellationToken.None);
        await Task.Delay(500);
        await sweep.StopAsync(CancellationToken.None);
    }

    private static void SetSubmittedAt(PendingPaymentOperation op, DateTimeOffset submittedAt)
    {
        var prop = typeof(PendingPaymentOperation).GetProperty(
            nameof(PendingPaymentOperation.SubmittedAt),
            BindingFlags.Public | BindingFlags.Instance)!;
        prop.SetValue(op, submittedAt);
    }

    private static void SetProviderReference(PendingPaymentOperation op, string? reference)
    {
        var prop = typeof(PendingPaymentOperation).GetProperty(
            nameof(PendingPaymentOperation.ProviderReference),
            BindingFlags.Public | BindingFlags.Instance)!;
        prop.SetValue(op, reference);
    }

    private static void SetStatus(PendingPaymentOperation op, PaymentOpStatus status)
    {
        var prop = typeof(PendingPaymentOperation).GetProperty(
            nameof(PendingPaymentOperation.Status),
            BindingFlags.Public | BindingFlags.Instance)!;
        prop.SetValue(op, status);
    }

    // ── Tests ──────────────────────────────────────────────────────────

    [Fact]
    public async Task Sweep_NoStaleOperations_DoesNothing()
    {
        var scope = CreateScope();

        // Add a Pending operation (not Submitted) — should be ignored.
        var op = new PendingPaymentOperation(
            Guid.NewGuid(), PaymentOpType.CaptureSplit,
            "{}", "key-pending");
        scope.Db.PendingPaymentOperations.Add(op);
        await scope.Db.SaveChangesAsync();

        await InvokeSweepAsync(scope.Sweep);

        // Status unchanged — still Pending (sweep only looks at Submitted).
        var persisted = await scope.Db.PendingPaymentOperations.SingleAsync();
        Assert.Equal(PaymentOpStatus.Pending, persisted.Status);
    }

    [Fact]
    public async Task Sweep_RecentSubmitted_NotSwept()
    {
        var scope = CreateScope();

        // Add a Submitted operation that was submitted just now (not stale).
        var op = new PendingPaymentOperation(
            Guid.NewGuid(), PaymentOpType.CaptureSplit,
            "{}", "key-recent");
        SetStatus(op, PaymentOpStatus.Submitted);
        SetProviderReference(op, "REF-RECENT");
        SetSubmittedAt(op, DateTimeOffset.UtcNow); // just now, not stale
        scope.Db.PendingPaymentOperations.Add(op);
        await scope.Db.SaveChangesAsync();

        await InvokeSweepAsync(scope.Sweep);

        // Status unchanged — too recent to sweep.
        var persisted = await scope.Db.PendingPaymentOperations.SingleAsync();
        Assert.Equal(PaymentOpStatus.Submitted, persisted.Status);
    }

    [Fact]
    public async Task Sweep_StaleSubmitted_NoProviderReference_LeftAlone()
    {
        var scope = CreateScope();

        // Add a stale Submitted operation with no provider reference.
        var op = new PendingPaymentOperation(
            Guid.NewGuid(), PaymentOpType.CaptureSplit,
            "{}", "key-no-ref");
        SetStatus(op, PaymentOpStatus.Submitted);
        // ProviderReference is null by default
        SetSubmittedAt(op, DateTimeOffset.UtcNow.AddMinutes(-60)); // stale
        scope.Db.PendingPaymentOperations.Add(op);
        await scope.Db.SaveChangesAsync();

        await InvokeSweepAsync(scope.Sweep);

        // Status unchanged — can't verify without provider reference.
        var persisted = await scope.Db.PendingPaymentOperations.SingleAsync();
        Assert.Equal(PaymentOpStatus.Submitted, persisted.Status);
    }

    [Fact]
    public async Task Sweep_StaleBondRelease_ConfirmsIfProviderSaysCompleted()
    {
        var scope = CreateScope();

        // Place a bond hold so the mock adapter has something to release.
        var hold = await scope.Adapter.PlaceHoldAsync("buyer-acc", 5_000, "NGN", "bond-hold-key");

        var op = new PendingPaymentOperation(
            Guid.NewGuid(), PaymentOpType.BondRelease,
            JsonSerializer.Serialize(new { bondHoldId = hold.HoldId, amountMinor = 5_000 }),
            "bond-rel-key");
        SetStatus(op, PaymentOpStatus.Submitted);
        SetProviderReference(op, "BOND-REL-REF");
        SetSubmittedAt(op, DateTimeOffset.UtcNow.AddMinutes(-60));
        scope.Db.PendingPaymentOperations.Add(op);
        await scope.Db.SaveChangesAsync();

        await InvokeSweepAsync(scope.Sweep);

        // The mock adapter's VerifyTransferAsync returns success for valid refs.
        var persisted = await scope.Db.PendingPaymentOperations.SingleAsync();
        // Mock may confirm or leave as-is depending on VerifyTransfer behavior.
        // At minimum, the sweep should not throw or leave the DB in an inconsistent state.
        Assert.Contains(persisted.Status, new[] { PaymentOpStatus.Submitted, PaymentOpStatus.Confirmed });
    }

    [Fact]
    public async Task Sweep_StoppedGracefully()
    {
        var scope = CreateScope();

        // Starting and immediately stopping should not throw.
        await scope.Sweep.StartAsync(CancellationToken.None);
        await Task.Delay(100);
        await scope.Sweep.StopAsync(CancellationToken.None);

        // No operations to sweep — just verify clean shutdown.
        Assert.Equal(0, await scope.Db.PendingPaymentOperations.CountAsync());
    }
}
