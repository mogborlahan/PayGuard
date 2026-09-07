using Microsoft.EntityFrameworkCore;
using PayGuard.Dispute.Domain;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Shared.Enums;

namespace PayGuard.Dispute.Tests;

public class DisputeRepositoryProposalTests : IDisposable
{
    private readonly DisputeDbContext _ctx;
    private readonly DisputeRepository _repository;
    private readonly Guid _disputeId = Guid.NewGuid();

    public DisputeRepositoryProposalTests()
    {
        _ctx = new DisputeDbContext(
            new DbContextOptionsBuilder<DisputeDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .Options);
        _repository = new DisputeRepository(_ctx);
    }

    public void Dispose() => _ctx.Dispose();

    private static DisputeResolutionProposal Proposal(Guid disputeId, int buyerBps, int sellerBps, bool executed) =>
        new()
        {
            DisputeId = disputeId,
            ProposedByAdminId = Guid.NewGuid(),
            BuyerBps = buyerBps,
            SellerBps = sellerBps,
            Severity = DisputeSeverity.ItemNotAsDescribed,
            FaultParty = FaultParty.SellerFault,
            Notes = "test ruling",
            Executed = executed,
            CreatedAt = DateTime.UtcNow
        };

    [Fact]
    public async Task GetExecutedProposalAsync_ReturnsMostRecentExecutedProposal()
    {
        _ctx.DisputeResolutionProposals.Add(Proposal(_disputeId, 2000, 8000, executed: true));
        _ctx.DisputeResolutionProposals.Add(Proposal(_disputeId, 3000, 7000, executed: true));
        await _ctx.SaveChangesAsync();

        await Task.Delay(2);
        _ctx.DisputeResolutionProposals.Add(Proposal(_disputeId, 1000, 9000, executed: true));
        await _ctx.SaveChangesAsync();

        var result = await _repository.GetExecutedProposalAsync(_disputeId);

        Assert.NotNull(result);
        Assert.True(result!.Executed);
        Assert.Equal(1000, result.BuyerBps);
        Assert.Equal(9000, result.SellerBps);
    }

    [Fact]
    public async Task GetExecutedProposalAsync_IgnoresRejectedAndPending()
    {
        _ctx.DisputeResolutionProposals.Add(Proposal(_disputeId, 4000, 6000, executed: false)) /* pending */;
        var rejected = Proposal(_disputeId, 2500, 7500, executed: false);
        rejected.Rejected = true;
        _ctx.DisputeResolutionProposals.Add(rejected);

        _ctx.DisputeResolutionProposals.Add(Proposal(_disputeId, 5000, 5000, executed: true));
        await _ctx.SaveChangesAsync();

        var result = await _repository.GetExecutedProposalAsync(_disputeId);

        Assert.NotNull(result);
        Assert.True(result!.Executed);
        Assert.Equal(5000, result.BuyerBps);
    }

    [Fact]
    public async Task GetExecutedProposalAsync_WhenNoneExecuted_ReturnsNull()
    {
        _ctx.DisputeResolutionProposals.Add(Proposal(_disputeId, 4000, 6000, executed: false));
        await _ctx.SaveChangesAsync();

        var result = await _repository.GetExecutedProposalAsync(_disputeId);

        Assert.Null(result);
    }

    [Fact]
    public async Task GetAllPendingProposalsAsync_ReturnsAllUnresolvedProposalsAcrossDisputes()
    {
        var disputeA = Guid.NewGuid();
        var disputeB = Guid.NewGuid();

        _ctx.DisputeResolutionProposals.Add(Proposal(disputeA, 4000, 6000, executed: false));
        _ctx.DisputeResolutionProposals.Add(Proposal(disputeA, 5000, 5000, executed: true));
        var rejected = Proposal(disputeB, 3000, 7000, executed: false);
        rejected.Rejected = true;
        _ctx.DisputeResolutionProposals.Add(rejected);
        _ctx.DisputeResolutionProposals.Add(Proposal(disputeB, 6000, 4000, executed: false));
        await _ctx.SaveChangesAsync();

        var result = await _repository.GetAllPendingProposalsAsync();

        Assert.Equal(2, result.Count);
        Assert.All(result, p => Assert.False(p.Executed));
        Assert.All(result, p => Assert.False(p.Rejected));
    }

    [Fact]
    public async Task GetAllPendingProposalsAsync_WhenNonePending_ReturnsEmpty()
    {
        _ctx.DisputeResolutionProposals.Add(Proposal(_disputeId, 5000, 5000, executed: true));
        await _ctx.SaveChangesAsync();

        var result = await _repository.GetAllPendingProposalsAsync();

        Assert.Empty(result);
    }

    [Fact]
    public async Task GetProposalByIdAsync_ReturnsProposalById()
    {
        var proposal = Proposal(_disputeId, 7000, 3000, executed: false);
        _ctx.DisputeResolutionProposals.Add(proposal);
        await _ctx.SaveChangesAsync();

        var result = await _repository.GetProposalByIdAsync(proposal.Id);

        Assert.NotNull(result);
        Assert.Equal(proposal.Id, result!.Id);
        Assert.Equal(7000, result.BuyerBps);
        Assert.False(result.Executed);
    }

    [Fact]
    public async Task GetProposalByIdAsync_WhenNotFound_ReturnsNull()
    {
        var result = await _repository.GetProposalByIdAsync(Guid.NewGuid());

        Assert.Null(result);
    }
}
