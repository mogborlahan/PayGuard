using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayGuard.AdminApi.Controllers;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;

namespace PayGuard.AdminApi.Tests.UnitTests;

public class PaymentOpsControllerTests : IDisposable
{
    private readonly EscrowDbContext _db;
    private readonly PaymentOpsController _controller;

    public PaymentOpsControllerTests()
    {
        var options = new DbContextOptionsBuilder<EscrowDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _db = new EscrowDbContext(options);
        _controller = new PaymentOpsController(_db);
    }

    public void Dispose() => _db.Dispose();

    private async Task<PendingPaymentOperation> SeedOpAsync(
        PaymentOpStatus status = PaymentOpStatus.Pending,
        PaymentOpType opType = PaymentOpType.Refund,
        int attemptCount = 0)
    {
        var op = new PendingPaymentOperation(Guid.NewGuid(), opType, "{}", Guid.NewGuid().ToString("N"));
        // Internal setters — use EF Core's change tracker to bypass
        if (status != PaymentOpStatus.Pending || attemptCount != 0)
        {
            _db.Attach(op);
            if (status != PaymentOpStatus.Pending)
                _db.Entry(op).Property(nameof(PendingPaymentOperation.Status)).CurrentValue = status;
            if (attemptCount != 0)
                _db.Entry(op).Property(nameof(PendingPaymentOperation.AttemptCount)).CurrentValue = attemptCount;
            if (status == PaymentOpStatus.Failed)
                _db.Entry(op).Property(nameof(PendingPaymentOperation.LastError)).CurrentValue = "Provider timeout";
        }
        _db.PendingPaymentOperations.Add(op);
        await _db.SaveChangesAsync();
        _db.Entry(op).State = EntityState.Detached;
        return op;
    }

    // ── ListOperations ────────────────────────────────────────────────

    [Fact]
    public async Task ListOperations_ReturnsAll()
    {
        await SeedOpAsync(PaymentOpStatus.Pending);
        await SeedOpAsync(PaymentOpStatus.Confirmed);

        var result = await _controller.ListOperations();
        var ok = result as OkObjectResult;
        Assert.NotNull(ok);
        var total = ok!.Value!.GetType().GetProperty("total")!.GetValue(ok.Value) as int?;
        Assert.Equal(2, total);
    }

    [Fact]
    public async Task ListOperations_FilterByStatus()
    {
        await SeedOpAsync(PaymentOpStatus.Pending);
        await SeedOpAsync(PaymentOpStatus.Failed);

        var result = await _controller.ListOperations(status: "Failed");
        var ok = result as OkObjectResult;
        var total = ok!.Value!.GetType().GetProperty("total")!.GetValue(ok.Value) as int?;
        Assert.Equal(1, total);
    }

    [Fact]
    public async Task ListOperations_FilterByType()
    {
        await SeedOpAsync(opType: PaymentOpType.Refund);
        await SeedOpAsync(opType: PaymentOpType.BondHold);

        var result = await _controller.ListOperations(opType: "BondHold");
        var ok = result as OkObjectResult;
        var total = ok!.Value!.GetType().GetProperty("total")!.GetValue(ok.Value) as int?;
        Assert.Equal(1, total);
    }

    // ── GetOperation ──────────────────────────────────────────────────

    [Fact]
    public async Task GetOperation_Exists_ReturnsOk()
    {
        var op = await SeedOpAsync(PaymentOpStatus.Confirmed);
        var result = await _controller.GetOperation(op.Id);
        var ok = result as OkObjectResult;
        Assert.NotNull(ok);
    }

    [Fact]
    public async Task GetOperation_NotFound_ReturnsNotFound()
    {
        var result = await _controller.GetOperation(Guid.NewGuid());
        Assert.IsType<NotFoundResult>(result);
    }

    // ── RetryOperation ────────────────────────────────────────────────

    [Fact]
    public async Task RetryOperation_Failed_Op_ResetsToPending()
    {
        var op = await SeedOpAsync(PaymentOpStatus.Failed, attemptCount: 5);

        var result = await _controller.RetryOperation(op.Id);
        var ok = result as OkObjectResult;
        Assert.NotNull(ok);

        var refreshed = await _db.PendingPaymentOperations.FindAsync(op.Id);
        Assert.Equal(PaymentOpStatus.Pending, refreshed!.Status);
        Assert.Equal(0, refreshed.AttemptCount);
        Assert.Null(refreshed.LastError);
    }

    [Fact]
    public async Task RetryOperation_Confirmed_Op_ReturnsBadRequest()
    {
        var op = await SeedOpAsync(PaymentOpStatus.Confirmed);
        var result = await _controller.RetryOperation(op.Id);
        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task RetryOperation_NotFound_ReturnsNotFound()
    {
        var result = await _controller.RetryOperation(Guid.NewGuid());
        Assert.IsType<NotFoundResult>(result);
    }

    // ── GetHealth ─────────────────────────────────────────────────────

    [Fact]
    public async Task GetHealth_ReturnsCounts()
    {
        await SeedOpAsync(PaymentOpStatus.Pending);
        await SeedOpAsync(PaymentOpStatus.Pending);
        await SeedOpAsync(PaymentOpStatus.Failed);

        var result = await _controller.GetHealth();
        var ok = result as OkObjectResult;
        Assert.NotNull(ok);
    }
}
