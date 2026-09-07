using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using PayGuard.Admin.Infrastructure;
using PayGuard.AdminApi.Controllers;
using PayGuard.Dispute.Domain;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Shared.Enums;
using DisputeEntity = PayGuard.Dispute.Domain.Dispute;

namespace PayGuard.AdminApi.Tests.UnitTests;

/// <summary>
/// Tests the G11 senior-only ruling gate: escalated (senior-tier) disputes can only be
/// proposed on / approved by a SuperAdmin — everyone else gets 403 from the controller,
/// while the ordinary path stays open for regular admins.
/// </summary>
public class RulingsControllerSeniorGateTests : IDisposable
{
    private readonly DisputeDbContext _disputeDb;
    private readonly DisputeRepository _disputeRepository;
    private readonly DisputeResolutionService _resolutionService;
    private readonly AdminDbContext _adminDb;
    private readonly AdminService _adminService;
    private readonly RulingsController _controller;

    private readonly Guid _adminId = Guid.NewGuid();

    public RulingsControllerSeniorGateTests()
    {
        _disputeDb = new DisputeDbContext(
            new DbContextOptionsBuilder<DisputeDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .Options);
        _disputeRepository = new DisputeRepository(_disputeDb);
        _resolutionService = new DisputeResolutionService(
            _disputeRepository, escrow: null, Mock.Of<ILogger<DisputeResolutionService>>());

        _adminDb = new AdminDbContext(
            new DbContextOptionsBuilder<AdminDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .Options);
        _adminService = new AdminService(new AdminRepository(
            _adminDb, Mock.Of<ILogger<AdminRepository>>()));

        _controller = new RulingsController(
            disputeService: new DisputeService(
                _disputeRepository, notificationService: null!, lockService: null!,
                moderationService: null, Mock.Of<ILogger<DisputeService>>()),
            disputeRepository: _disputeRepository,
            resolutionService: _resolutionService,
            escrowService: null!,
            bondSettlement: null!,
            adminService: _adminService,
            logger: Mock.Of<ILogger<RulingsController>>());
    }

    public void Dispose()
    {
        _disputeDb.Dispose();
        _adminDb.Dispose();
    }

    // ── Helpers ────────────────────────────────────────────

    private void SetPrincipal(params string[] roles)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, _adminId.ToString()) };
        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"))
            }
        };
    }

    private async Task<Guid> SeedDisputeAsync(bool escalated)
    {
        var dispute = new DisputeEntity(Guid.NewGuid(), _adminId, "Item not as described");
        if (escalated)
            dispute.MarkEscalated(_adminId, "needs the senior tier");
        await _disputeRepository.AddAsync(dispute);
        return dispute.Id;
    }

    private async Task SeedAdminAccountAsync(bool senior)
    {
        _disputeDb.AdminAccounts.Add(new AdminAccount
        {
            UserId = _adminId,
            Active = true,
            IsSenior = senior
        });
        await _disputeDb.SaveChangesAsync();
    }

    private static ProposeRulingRequest ValidRequest() => new(
        Resolution: "The seller never delivered the item despite repeated promises to ship, so the escrow must be refunded in full to the buyer.",
        Severity: DisputeSeverity.MinorQualityComplaint,
        FaultParty: FaultParty.SellerFault,
        ResolutionType: DisputeResolutionType.BuyerFull);

    private async Task<DisputeResolutionProposal> SeedProposalAsync(Guid disputeId)
    {
        var proposal = new DisputeResolutionProposal
        {
            DisputeId = disputeId,
            ProposedByAdminId = Guid.NewGuid(),
            BuyerBps = 0,
            SellerBps = 10000,
            Severity = DisputeSeverity.MinorQualityComplaint,
            FaultParty = FaultParty.SellerFault,
            Notes = "Release the full escrow to the seller — delivery proof is on record and the buyer accepted the item.",
        };
        await _disputeRepository.AddProposalAsync(proposal);
        return proposal;
    }

    // ── Propose gate ──────────────────────────────────────

    [Fact]
    public async Task Propose_OnEscalatedDispute_AsNonSenior_Returns403()
    {
        var disputeId = await SeedDisputeAsync(escalated: true);
        SetPrincipal("Admin");

        var result = await _controller.Propose(disputeId, ValidRequest());

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status403Forbidden, objectResult.StatusCode);
    }

    [Fact]
    public async Task Propose_OnEscalatedDispute_AsSuperAdmin_IsAccepted()
    {
        var disputeId = await SeedDisputeAsync(escalated: true);
        await SeedAdminAccountAsync(senior: true);
        SetPrincipal("SuperAdmin");

        var result = await _controller.Propose(disputeId, ValidRequest());

        var accepted = Assert.IsType<AcceptedResult>(result);
        var pending = Assert.IsType<AdminPendingRulingResult>(accepted.Value);
        // Escalated disputes keep the senior quorum even without escrow context.
        Assert.Equal(3, pending.RequiredApprovals);
        Assert.Equal(DisputeResolutionType.BuyerFull.ToString(), pending.ResolutionType);
    }

    [Fact]
    public async Task Propose_OnNonEscalatedDispute_AsRegularAdmin_IsAccepted()
    {
        var disputeId = await SeedDisputeAsync(escalated: false);
        await SeedAdminAccountAsync(senior: false);
        SetPrincipal("Admin");

        var result = await _controller.Propose(disputeId, ValidRequest());

        var accepted = Assert.IsType<AcceptedResult>(result);
        var pending = Assert.IsType<AdminPendingRulingResult>(accepted.Value);
        Assert.Equal(2, pending.RequiredApprovals);
    }

    // ── Confirm gate ──────────────────────────────────────

    [Fact]
    public async Task Confirm_OnEscalatedDispute_AsNonSenior_Returns403()
    {
        var disputeId = await SeedDisputeAsync(escalated: true);
        var proposal = await SeedProposalAsync(disputeId);
        SetPrincipal("Admin");

        var result = await _controller.Confirm(proposal.Id);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status403Forbidden, objectResult.StatusCode);
    }

    [Fact]
    public async Task Confirm_OnNonEscalatedDispute_AsRegularAdmin_RecordsApproval()
    {
        var disputeId = await SeedDisputeAsync(escalated: false);
        var proposal = await SeedProposalAsync(disputeId);
        await SeedAdminAccountAsync(senior: false);
        SetPrincipal("Admin");

        var result = await _controller.Confirm(proposal.Id);

        // Quorum not yet met (1 of 2) → 202 with the pending state.
        var accepted = Assert.IsType<AcceptedResult>(result);
        var pending = Assert.IsType<AdminPendingRulingResult>(accepted.Value);
        Assert.Equal(1, pending.ApprovalCount);
        Assert.Equal(2, pending.RequiredApprovals);
        Assert.False(pending.IsMine); // proposer was a different admin
    }
}