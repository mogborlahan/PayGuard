using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using PayGuard.Dispute.Domain;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Shared.Enums;
using DisputeEntity = PayGuard.Dispute.Domain.Dispute;

namespace PayGuard.Dispute.Tests;

public class DisputeResolutionServiceTests : IDisposable
{
    private readonly DisputeDbContext _ctx;
    private readonly DisputeRepository _repository;
    private readonly DisputeResolutionService _service;

    private readonly Guid _adminA = Guid.NewGuid();
    private readonly Guid _adminB = Guid.NewGuid();
    private readonly Guid _adminC = Guid.NewGuid();
    private readonly Guid _adminD = Guid.NewGuid();
    private readonly Guid _adminE = Guid.NewGuid();
    private readonly Guid _adminF = Guid.NewGuid();
    private readonly Guid _inactiveAdmin = Guid.NewGuid();
    private readonly Guid _buyer = Guid.NewGuid();
    private readonly Guid _transactionId = Guid.NewGuid();

    public DisputeResolutionServiceTests()
    {
        var dbName = Guid.NewGuid().ToString();
        _ctx = new DisputeDbContext(
            new DbContextOptionsBuilder<DisputeDbContext>()
                .UseInMemoryDatabase(databaseName: dbName)
                .Options);
        _repository = new DisputeRepository(_ctx);
        _service = new DisputeResolutionService(
            _repository,
            Mock.Of<ILogger<DisputeResolutionService>>());

        // Seed active admins (A/B/E regular, C/D/F senior) + one inactive admin. The service
        // re-validates every actor against AdminAccount, so tests seed valid accounts.
        _ctx.AdminAccounts.AddRange(
            new AdminAccount { UserId = _adminA, Active = true, IsSenior = false },
            new AdminAccount { UserId = _adminB, Active = true, IsSenior = false },
            new AdminAccount { UserId = _adminC, Active = true, IsSenior = true },
            new AdminAccount { UserId = _adminD, Active = true, IsSenior = true },
            new AdminAccount { UserId = _adminF, Active = true, IsSenior = true },
            new AdminAccount { UserId = _adminE, Active = true, IsSenior = false },
            new AdminAccount { UserId = _inactiveAdmin, Active = false, IsSenior = false });
        _ctx.SaveChanges();
    }

    private async Task<Guid> SeedOpenDisputeAsync()
    {
        var dispute = new DisputeEntity(_transactionId, _buyer, "Item not as described");
        await _repository.AddAsync(dispute);
        return dispute.Id;
    }

    private async Task<Guid> SeedEscalatedDisputeAsync()
    {
        var disputeId = await SeedOpenDisputeAsync();
        var dispute = await _repository.GetByIdAsync(disputeId);
        dispute!.MarkEscalated(_adminA);
        await _repository.UpdateAsync(dispute);
        return disputeId;
    }

    private const string Rationale = "The item did not match its listing description in material ways.";

    [Fact]
    public async Task Propose_RecordsProposerVote_TwentyCharRationaleRequired()
    {
        var disputeId = await SeedOpenDisputeAsync();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.ProposeResolutionAsync(disputeId, _adminA, 0, 10000, "too short",
                DisputeSeverity.ItemNotAsDescribed, FaultParty.SellerFault));
    }

    [Fact]
    public async Task Propose_CreatesProposalWithProposerFirstVote_NotExecuted()
    {
        var disputeId = await SeedOpenDisputeAsync();

        var (proposal, executed) = await _service.ProposeResolutionAsync(
            disputeId, _adminA, 0, 10000, Rationale, DisputeSeverity.ConfirmedFraud, FaultParty.SellerFault);

        Assert.False(executed);
        Assert.Equal(disputeId, proposal.DisputeId);
        Assert.Equal(_adminA, proposal.ProposedByAdminId);
        Assert.Single(proposal.Approvals);
        Assert.Equal(_adminA, proposal.Approvals.Single().AdminId);
        Assert.False(string.IsNullOrWhiteSpace(proposal.EvidenceMerkleRootAtProposal));
    }

    [Fact]
    public async Task Approve_BySecondDistinctAdmin_ExecutesProposalAndResolvesDispute()
    {
        var disputeId = await SeedOpenDisputeAsync();
        var (proposal, _) = await _service.ProposeResolutionAsync(
            disputeId, _adminA, 3000, 7000, Rationale, DisputeSeverity.ItemNotAsDescribed, FaultParty.BuyerRemorse);

        Assert.False(proposal.Executed);

        var executed = await _service.ApproveResolutionAsync(proposal.Id, _adminB);

        Assert.True(executed);

        var refreshed = await _repository.GetProposalWithApprovalsAsync(proposal.Id);
        Assert.NotNull(refreshed);
        Assert.True(refreshed.Executed);
        Assert.Equal(2, refreshed.Approvals.Count);

        var dispute = await _repository.GetByIdAsync(disputeId);
        Assert.NotNull(dispute);
        Assert.Equal(DisputeStatus.Resolved, dispute.Status);
        Assert.Equal(DisputeResolutionType.Split, dispute.ResolutionType);
        Assert.Equal(3000, dispute.ResolutionBuyerBps);
        Assert.Equal(7000, dispute.ResolutionSellerBps);
    }

    [Fact]
    public async Task Approve_SameAdminTwice_Throws()
    {
        var disputeId = await SeedOpenDisputeAsync();
        var (proposal, _) = await _service.ProposeResolutionAsync(
            disputeId, _adminA, 10000, 0, Rationale, DisputeSeverity.ItemNotAsDescribed, FaultParty.BuyerRemorse);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.ApproveResolutionAsync(proposal.Id, _adminA));
    }

    [Fact]
    public async Task Approve_MissingOneVote_DoesNotExecute()
    {
        var disputeId = await SeedOpenDisputeAsync();
        var (proposal, _) = await _service.ProposeResolutionAsync(
            disputeId, _adminA, 0, 10000, Rationale, DisputeSeverity.ConfirmedFraud, FaultParty.SellerFault);

        Assert.False(proposal.Executed);

        var disputeBefore = await _repository.GetByIdAsync(disputeId);
        Assert.NotNull(disputeBefore);
        Assert.Equal(DisputeStatus.Open, disputeBefore.Status);
    }

    [Fact]
    public async Task RequiredApprovals_IsTwo_ForNonEscalatedDispute()
    {
        var disputeId = await SeedOpenDisputeAsync();
        var required = await _service.RequiredApprovalsForDisputeAsync(disputeId);
        Assert.Equal(2, required);
    }

    [Fact]
    public async Task Reject_PendingProposal_MarksRejectedAndBlocksApproval()
    {
        var disputeId = await SeedOpenDisputeAsync();
        var (proposal, _) = await _service.ProposeResolutionAsync(
            disputeId, _adminA, 0, 10000, Rationale, DisputeSeverity.ConfirmedFraud, FaultParty.SellerFault);

        await _service.RejectResolutionAsync(proposal.Id, _adminA);

        var rejected = await _repository.GetProposalWithApprovalsAsync(proposal.Id);
        Assert.NotNull(rejected);
        Assert.True(rejected.Rejected);
        Assert.NotNull(rejected.RejectedAt);
        Assert.False(rejected.Executed);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.ApproveResolutionAsync(proposal.Id, _adminB));
    }

    [Fact]
    public async Task Propose_AlwaysRequiresSecondAdmin_NeverExecutesOnProposal()
    {
        var disputeId = await SeedOpenDisputeAsync();

        var (proposal, executed) = await _service.ProposeResolutionAsync(
            disputeId, _adminA, 0, 10000, Rationale, DisputeSeverity.ItemNotAsDescribed, FaultParty.BuyerRemorse);

        Assert.False(executed);
        Assert.False(proposal.Executed);

        var dispute = await _repository.GetByIdAsync(disputeId);
        Assert.NotNull(dispute);
        Assert.Equal(DisputeStatus.Open, dispute.Status);
    }

    [Fact]
    public async Task Propose_ByInactiveAdmin_Throws()
    {
        var disputeId = await SeedOpenDisputeAsync();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.ProposeResolutionAsync(disputeId, _inactiveAdmin, 0, 10000, Rationale,
                DisputeSeverity.ItemNotAsDescribed, FaultParty.SellerFault));
    }

    [Fact]
    public async Task RequiredApprovals_Escalated_IsThree()
    {
        var disputeId = await SeedEscalatedDisputeAsync();
        var required = await _service.RequiredApprovalsForDisputeAsync(disputeId);
        Assert.Equal(3, required);
    }

    [Fact]
    public async Task EscalatedDispute_ProposeByNonSenior_Throws()
    {
        var disputeId = await SeedEscalatedDisputeAsync();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.ProposeResolutionAsync(disputeId, _adminA, 0, 10000, Rationale,
                DisputeSeverity.ConfirmedFraud, FaultParty.SellerFault));
    }

    [Fact]
    public async Task EscalatedDispute_ApprovalByNonSenior_Throws()
    {
        var disputeId = await SeedEscalatedDisputeAsync();
        var (proposal, _) = await _service.ProposeResolutionAsync(
            disputeId, _adminC, 3000, 7000, Rationale, DisputeSeverity.ConfirmedFraud, FaultParty.BuyerRemorse);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _service.ApproveResolutionAsync(proposal.Id, _adminA));
    }

    [Fact]
    public async Task EscalatedDispute_RequiresThreeSeniorApprovals_BeforeExecution()
    {
        var disputeId = await SeedEscalatedDisputeAsync();
        var (proposal, executed) = await _service.ProposeResolutionAsync(
            disputeId, _adminC, 3000, 7000, Rationale, DisputeSeverity.ConfirmedFraud, FaultParty.BuyerRemorse);

        Assert.False(executed);

        // One more senior vote is not enough — escalated quorum is 3 (proposer + 2 more seniors).
        var second = await _service.ApproveResolutionAsync(proposal.Id, _adminD);
        Assert.False(second);

        var stillOpen = await _repository.GetByIdAsync(disputeId);
        Assert.NotNull(stillOpen);
        Assert.Equal(DisputeStatus.Escalated, stillOpen.Status);

        // Third distinct senior reaches quorum and executes.
        var third = await _service.ApproveResolutionAsync(proposal.Id, _adminF);
        Assert.True(third);

        var refreshed = await _repository.GetProposalWithApprovalsAsync(proposal.Id);
        Assert.NotNull(refreshed);
        Assert.True(refreshed.Executed);
        Assert.Equal(3, refreshed.Approvals.Count);

        var dispute = await _repository.GetByIdAsync(disputeId);
        Assert.NotNull(dispute);
        Assert.Equal(DisputeStatus.Finalized, dispute.Status);
    }

    // ── High-value quorum tier (G9) ──────────────────────────────────────

    /// <summary>
    /// Builds a dispute whose escrow transaction carries the given (naira-major) amount,
    /// shared with an escrow-aware resolution service so the high-value tier applies.
    /// </summary>
    private async Task<(DisputeResolutionService Service, DisputeRepository Repo, Guid DisputeId)> CreateHighValueScenarioAsync(decimal amount)
    {
        var dbName = Guid.NewGuid().ToString();
        var disputeCtx = new DisputeDbContext(
            new DbContextOptionsBuilder<DisputeDbContext>().UseInMemoryDatabase(databaseName: dbName).Options);
        var escrowCtx = new EscrowDbContext(
            new DbContextOptionsBuilder<EscrowDbContext>().UseInMemoryDatabase(databaseName: dbName).Options);

        disputeCtx.AdminAccounts.AddRange(
            new AdminAccount { UserId = _adminA, Active = true, IsSenior = false },
            new AdminAccount { UserId = _adminB, Active = true, IsSenior = false },
            new AdminAccount { UserId = _adminC, Active = true, IsSenior = true },
            new AdminAccount { UserId = _adminD, Active = true, IsSenior = true },
            new AdminAccount { UserId = _adminE, Active = true, IsSenior = false },
            new AdminAccount { UserId = _adminF, Active = true, IsSenior = true });

        var repo = new DisputeRepository(disputeCtx);
        var service = new DisputeResolutionService(
            repo, escrowCtx, Mock.Of<ILogger<DisputeResolutionService>>());

        var txn = new Transaction(
            _buyer, Guid.NewGuid(), amount, "NGN", "High-value escrow", 7);
        escrowCtx.Transactions.Add(txn);
        await escrowCtx.SaveChangesAsync();

        var dispute = new DisputeEntity(txn.Id, _buyer, "Item not as described");
        await repo.AddAsync(dispute);
        return (service, repo, dispute.Id);
    }

    [Fact]
    public async Task RequiredApprovals_IsThree_ForHighValueDispute()
    {
        var (service, _, disputeId) = await CreateHighValueScenarioAsync(amount: 10_000_000m);
        Assert.Equal(3, await service.RequiredApprovalsForDisputeAsync(disputeId));
    }

    [Fact]
    public async Task RequiredApprovals_IsTwo_BelowHighValueThreshold()
    {
        var (service, _, disputeId) = await CreateHighValueScenarioAsync(amount: 9_999_999.99m);
        Assert.Equal(2, await service.RequiredApprovalsForDisputeAsync(disputeId));
    }

    [Fact]
    public async Task HighValueDispute_RequiresThreeDistinctAdmins_BeforeExecution()
    {
        var (service, repo, disputeId) = await CreateHighValueScenarioAsync(amount: 25_000_000m);

        var (proposal, executed) = await service.ProposeResolutionAsync(
            disputeId, _adminA, 0, 10000, Rationale, DisputeSeverity.ConfirmedFraud, FaultParty.SellerFault);
        Assert.False(executed);

        // Second distinct admin reaches 2 of 3 — still not executed.
        Assert.False(await service.ApproveResolutionAsync(proposal.Id, _adminB));

        var pending = await repo.GetProposalWithApprovalsAsync(proposal.Id);
        Assert.NotNull(pending);
        Assert.Equal(2, pending.Approvals.Count);
        Assert.False(pending.Executed);

        // Third distinct admin reaches quorum and the ruling executes.
        Assert.True(await service.ApproveResolutionAsync(proposal.Id, _adminE));

        var refreshed = await repo.GetProposalWithApprovalsAsync(proposal.Id);
        Assert.NotNull(refreshed);
        Assert.True(refreshed.Executed);
        Assert.Equal(3, refreshed.Approvals.Count);

        var dispute = await repo.GetByIdAsync(disputeId);
        Assert.NotNull(dispute);
        Assert.Equal(DisputeStatus.Resolved, dispute.Status);
    }

    public void Dispose()
    {
        _ctx.Dispose();
    }
}
