using Microsoft.EntityFrameworkCore;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Shared.Enums;

namespace PayGuard.Web.Tests.RepositoryTests;

public class DisputeRepositoryTests
{
    private static DisputeDbContext CreateDbContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<DisputeDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;
        return new DisputeDbContext(options);
    }

    [Fact]
    public async Task AddAsync_PersistsDispute()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new DisputeRepository(ctx);
        var dispute = new PayGuard.Dispute.Domain.Dispute(Guid.NewGuid(), Guid.NewGuid(), "Item not as described");

        await repo.AddAsync(dispute);

        var saved = await ctx.Disputes.FindAsync(dispute.Id);
        Assert.NotNull(saved);
        Assert.Equal("Item not as described", saved!.Reason);
        Assert.Equal(DisputeStatus.Open, saved.Status);
    }

    [Fact]
    public async Task GetByIdAsync_ReturnsDisputeWithEvidence()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new DisputeRepository(ctx);
        var dispute = new PayGuard.Dispute.Domain.Dispute(Guid.NewGuid(), Guid.NewGuid(), "Damaged goods");
        dispute.AddEvidence(Guid.NewGuid(), "https://evidence.url/image.jpg", "Photo of damage");
        ctx.Disputes.Add(dispute);
        await ctx.SaveChangesAsync();

        var result = await repo.GetByIdAsync(dispute.Id);

        Assert.NotNull(result);
        Assert.Single(result!.Evidence);
        Assert.Equal("Photo of damage", result.Evidence.First().Description);
    }

    [Fact]
    public async Task GetByUserAsync_ReturnsUserDisputes()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new DisputeRepository(ctx);
        var userId = Guid.NewGuid();

        ctx.Disputes.Add(new PayGuard.Dispute.Domain.Dispute(Guid.NewGuid(), userId, "Dispute 1"));
        ctx.Disputes.Add(new PayGuard.Dispute.Domain.Dispute(Guid.NewGuid(), userId, "Dispute 2"));
        ctx.Disputes.Add(new PayGuard.Dispute.Domain.Dispute(Guid.NewGuid(), Guid.NewGuid(), "Other dispute"));
        await ctx.SaveChangesAsync();

        var results = await repo.GetByUserAsync(userId);

        Assert.Equal(2, results.Count);
    }

    [Fact]
    public async Task GetByStatusAsync_FiltersByStatus()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new DisputeRepository(ctx);
        var open = new PayGuard.Dispute.Domain.Dispute(Guid.NewGuid(), Guid.NewGuid(), "Open dispute");
        var resolved = new PayGuard.Dispute.Domain.Dispute(Guid.NewGuid(), Guid.NewGuid(), "Resolved");
        resolved.Resolve(Guid.NewGuid(), "Resolved", DisputeSeverity.MinorQualityComplaint, FaultParty.SellerFault);
        ctx.Disputes.Add(open);
        ctx.Disputes.Add(resolved);
        await ctx.SaveChangesAsync();

        var openResults = await repo.GetByStatusAsync(DisputeStatus.Open);
        Assert.Single(openResults);

        var resolvedResults = await repo.GetByStatusAsync(DisputeStatus.Resolved);
        Assert.Single(resolvedResults);
    }

    [Fact]
    public async Task GetByTransactionAsync_ReturnsDisputesForTransaction()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new DisputeRepository(ctx);
        var txId = Guid.NewGuid();
        ctx.Disputes.Add(new PayGuard.Dispute.Domain.Dispute(txId, Guid.NewGuid(), "Issue 1"));
        ctx.Disputes.Add(new PayGuard.Dispute.Domain.Dispute(txId, Guid.NewGuid(), "Issue 2"));
        ctx.Disputes.Add(new PayGuard.Dispute.Domain.Dispute(Guid.NewGuid(), Guid.NewGuid(), "Other"));
        await ctx.SaveChangesAsync();

        var results = await repo.GetByTransactionAsync(txId);

        Assert.Equal(2, results.Count);
    }

    [Fact]
    public async Task Update_SavesChanges()
    {
        using var ctx = CreateDbContext(Guid.NewGuid().ToString());
        var repo = new DisputeRepository(ctx);
        var dispute = new PayGuard.Dispute.Domain.Dispute(Guid.NewGuid(), Guid.NewGuid(), "Issue");
        ctx.Disputes.Add(dispute);
        await ctx.SaveChangesAsync();

        dispute.Escalate(Guid.NewGuid(), "Escalated for review");
        await repo.UpdateAsync(dispute);

        var updated = await repo.GetByIdAsync(dispute.Id);
        Assert.NotNull(updated);
        Assert.Equal(DisputeStatus.UnderReview, updated!.Status);
    }
}
