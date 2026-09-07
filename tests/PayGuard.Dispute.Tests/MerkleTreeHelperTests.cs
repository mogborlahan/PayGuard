using Microsoft.EntityFrameworkCore;
using PayGuard.Dispute.Domain;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Shared.Enums;
using DisputeEntity = PayGuard.Dispute.Domain.Dispute;

namespace PayGuard.Dispute.Tests;

/// <summary>
/// Tests for the real merkle-root integrity anchor (C5): MerkleTreeHelper is deterministic,
/// order-independent and tamper-evident, and the resolution service anchors the per-item
/// evidence set at proposal time (EvidenceMerkleRootAtProposal).
/// </summary>
public class MerkleTreeHelperTests
{
    [Fact]
    public void ComputeRoot_IsDeterministic_AndIndependentOfInputOrder()
    {
        var a = MerkleTreeHelper.Hash("leaf-a");
        var b = MerkleTreeHelper.Hash("leaf-b");
        var c = MerkleTreeHelper.Hash("leaf-c");

        var forward = MerkleTreeHelper.ComputeRoot(new[] { a, b, c });
        var reverse = MerkleTreeHelper.ComputeRoot(new[] { c, b, a });

        Assert.Equal(forward, reverse);
        Assert.Equal(64, forward.Length);
    }

    [Fact]
    public void ComputeRoot_IsTamperEvident_AnyChangedLeafChangesRoot()
    {
        var a = MerkleTreeHelper.Hash("leaf-a");
        var b = MerkleTreeHelper.Hash("leaf-b");
        var tampered = MerkleTreeHelper.Hash("leaf-b-tampered");

        var original = MerkleTreeHelper.ComputeRoot(new[] { a, b });
        var altered = MerkleTreeHelper.ComputeRoot(new[] { a, tampered });

        Assert.NotEqual(original, altered);
    }

    [Fact]
    public void ComputeRoot_Empty_ReturnsAllZeroSentinel()
    {
        var root = MerkleTreeHelper.ComputeRoot(Array.Empty<string>());
        Assert.Equal(64, root.Length);
        Assert.All(root, ch => Assert.Equal('0', ch));
    }

    [Fact]
    public void ComputeRoot_ProducesLowercaseHex()
    {
        var root = MerkleTreeHelper.ComputeRoot(new[] { MerkleTreeHelper.Hash("x"), MerkleTreeHelper.Hash("y") });
        Assert.Equal(64, root.Length);
        Assert.All(root, ch => Assert.Contains(ch, "0123456789abcdef"));
    }

    [Fact]
    public async Task ProposeResolutionAsync_AnchorsEvidenceSet_AtProposalTime()
    {
        var dbName = Guid.NewGuid().ToString();
        using var ctx = new DisputeDbContext(
            new DbContextOptionsBuilder<DisputeDbContext>().UseInMemoryDatabase(dbName).Options);
        var repository = new DisputeRepository(ctx);

        var admin = Guid.NewGuid();
        ctx.AdminAccounts.Add(new AdminAccount { UserId = admin, Active = true, IsSenior = false });
        await ctx.SaveChangesAsync();

        var dispute = new DisputeEntity(Guid.NewGuid(), Guid.NewGuid(), "Item not as described");
        dispute.AddEvidence(Guid.NewGuid(), "https://cdn/evidence-a.pdf", "Invoice", MerkleTreeHelper.Hash("bytes-a"));
        await repository.AddAsync(dispute);

        var service = new DisputeResolutionService(repository, Microsoft.Extensions.Logging.Abstractions.NullLogger<DisputeResolutionService>.Instance);
        const string notes = "The item did not match its description in material ways.";

        var (proposal, _) = await service
            .ProposeResolutionAsync(dispute.Id, admin, 3000, 7000, notes, DisputeSeverity.ItemNotAsDescribed, FaultParty.SellerFault);

        Assert.False(string.IsNullOrWhiteSpace(proposal.EvidenceMerkleRootAtProposal));
        Assert.Equal(64, proposal.EvidenceMerkleRootAtProposal!.Length);
    }

    [Fact]
    public async Task ProposeResolutionAsync_AdditionalEvidence_ChangesAnchoredRoot()
    {
        var dbName = Guid.NewGuid().ToString();
        using var ctx = new DisputeDbContext(
            new DbContextOptionsBuilder<DisputeDbContext>().UseInMemoryDatabase(dbName).Options);
        var repository = new DisputeRepository(ctx);

        var adminA = Guid.NewGuid();
        var adminB = Guid.NewGuid();
        ctx.AdminAccounts.AddRange(
            new AdminAccount { UserId = adminA, Active = true, IsSenior = false },
            new AdminAccount { UserId = adminB, Active = true, IsSenior = false });
        await ctx.SaveChangesAsync();

        var service = new DisputeResolutionService(repository, Microsoft.Extensions.Logging.Abstractions.NullLogger<DisputeResolutionService>.Instance);
        const string notes = "The item did not match its description in material ways.";

        var disputeWithOne = new DisputeEntity(Guid.NewGuid(), Guid.NewGuid(), "Item not as described");
        disputeWithOne.AddEvidence(Guid.NewGuid(), "https://cdn/evidence-a.pdf", "Invoice", MerkleTreeHelper.Hash("bytes-a"));
        await repository.AddAsync(disputeWithOne);

        var disputeWithTwo = new DisputeEntity(Guid.NewGuid(), Guid.NewGuid(), "Item not as described");
        disputeWithTwo.AddEvidence(Guid.NewGuid(), "https://cdn/evidence-a.pdf", "Invoice", MerkleTreeHelper.Hash("bytes-a"));
        disputeWithTwo.AddEvidence(Guid.NewGuid(), "https://cdn/evidence-b.pdf", "Photo", MerkleTreeHelper.Hash("bytes-b"));
        await repository.AddAsync(disputeWithTwo);

        var (proposalOne, _) = await service
            .ProposeResolutionAsync(disputeWithOne.Id, adminA, 3000, 7000, notes, DisputeSeverity.ItemNotAsDescribed, FaultParty.SellerFault);
        var (proposalTwo, _) = await service
            .ProposeResolutionAsync(disputeWithTwo.Id, adminB, 3000, 7000, notes, DisputeSeverity.ItemNotAsDescribed, FaultParty.SellerFault);

        // Same ruling on disputes differing only by evidence must anchor different roots — the
        // arbiter's evidentiary view is tamper-evident and cannot be silently edited.
        Assert.NotEqual(proposalOne.EvidenceMerkleRootAtProposal, proposalTwo.EvidenceMerkleRootAtProposal);
    }
}
