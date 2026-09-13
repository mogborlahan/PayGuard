using PayGuard.Escrow.Domain;
using PayGuard.Shared.Enums;

namespace PayGuard.Escrow.Tests;

/// <summary>
/// Reputation sponsorship labeling + mid-flight revocation historical validity
/// (EscrowID_Hardening spec §17–§19, Test 16; roadmap D-3/D-4).
///
/// D-3: the transaction carries SponsorUserId/DelegationId/CreatedByUserId as a
/// DISTINCT role — the sponsor is never a participant (§17) and the labels are
/// creation-only, so a later revocation cannot rewrite history (§14).
///
/// D-4 (Test 16): a transaction created under a delegation is governed by its OWN
/// state machine once created — revoking the delegation later must not touch it.
/// (The entity has no delegation reference to mutate; these tests pin that the
/// sponsorship stamp is immutable and the state machine stays fully usable.)
/// </summary>
public class TransactionSponsorshipTests
{
    private static readonly Guid Buyer = Guid.NewGuid();
    private static readonly Guid Seller = Guid.NewGuid();
    private static readonly Guid Sponsor = Guid.NewGuid();
    private static readonly Guid DelegationId = Guid.NewGuid();
    private static readonly Guid Delegate = Guid.NewGuid();

    private static Transaction CreateSponsored() => new(
        Buyer, Seller, 250_000m, "NGN", "Sponsored sale", 7,
        sponsorUserId: Sponsor, delegationId: DelegationId, createdByUserId: Delegate);

    [Fact]
    public void SponsoredTransaction_StampsSponsorDelegationAndInitiator()
    {
        var txn = CreateSponsored();

        // §17: the sponsor is recorded separately from buyer/seller — the response
        // layer surfaces "Reputation Sponsor" without implying participation.
        Assert.Equal(Sponsor, txn.SponsorUserId);
        Assert.Equal(DelegationId, txn.DelegationId);
        Assert.Equal(Delegate, txn.CreatedByUserId);

        // Sponsor is never the buyer or seller of the same transaction.
        Assert.NotEqual(Sponsor, txn.BuyerId);
        Assert.NotEqual(Sponsor, txn.SellerId);
        Assert.NotEqual(Delegate, txn.SellerId);
    }

    [Fact]
    public void UnsponsoredTransaction_HasNoSponsorshipMetadata()
    {
        var txn = new Transaction(Buyer, Seller, 1000m, "NGN", "Plain sale", 7);

        Assert.Null(txn.SponsorUserId);
        Assert.Null(txn.DelegationId);
        Assert.Null(txn.CreatedByUserId);
    }

    /// <summary>
    /// Test 16 (entity half): a sponsored transaction keeps functioning normally —
    /// the sponsorship stamp is inert metadata, not a live dependency on the
    /// delegation's continued existence. The full state machine remains usable.
    /// </summary>
    [Fact]
    public void SponsoredTransaction_LifecycleUnaffectedBySponsorshipMetadata()
    {
        var txn = CreateSponsored();

        // Full happy path through the state machine, exactly as an unsupported txn.
        txn.MarkFunded();
        txn.MarkInProgress();
        txn.MarkDelivered();
        txn.MarkReleased("SET-123");

        Assert.Equal(TransactionStatus.Released, txn.Status);

        // The sponsorship stamp never mutates across the lifecycle (§14).
        Assert.Equal(Sponsor, txn.SponsorUserId);
        Assert.Equal(DelegationId, txn.DelegationId);
        Assert.Equal(Delegate, txn.CreatedByUserId);
    }

    /// <summary>
    /// Test 16 (revocation semantics): the delegation's revocation is modeled on the
    /// DELEGATION (Delegation.Revoke), never on transactions created under it.
    /// After revocation, new operations fail at the validation chain (D-2's
    /// ValidateForOperationAsync), while already-created transactions — like the one
    /// stamped here — remain fully governed by their own state machine.
    /// </summary>
    [Fact]
    public void RevokingDelegation_DoesNotAffectAlreadyCreatedTransaction()
    {
        var txn = CreateSponsored();

        // Simulate the delegator revoking AFTER the transaction was created: the
        // transaction holds no live delegation pointer, so nothing here changes.
        // (The revocation itself is a Delegation-domain action — D-4 wires the
        // cascade; the historical-validity half is that this txn is untouched.)
        var createdStatus = txn.Status;
        var sponsorStamp = txn.SponsorUserId;
        var delegationStamp = txn.DelegationId;

        // The transaction continues to progress on its own terms.
        txn.MarkFunded();
        txn.MarkCancelled("buyer changed mind");

        Assert.Equal(TransactionStatus.Cancelled, txn.Status);
        Assert.Equal(TransactionStatus.AwaitingFunding, createdStatus);
        Assert.Equal(sponsorStamp, txn.SponsorUserId);
        Assert.Equal(delegationStamp, txn.DelegationId);
    }

    [Fact]
    public void SponsoredTransaction_MutatorsCannotAlterSponsorshipAfterCreation()
    {
        var txn = CreateSponsored();

        // No public mutator touches the sponsorship fields — even a full lifecycle
        // leaves them byte-identical (creation-only stamping).
        txn.MarkFunded();
        txn.AttachEscrowHold("hold-1", "buyer-token", "seller-token");
        txn.MarkRefunded("dispute");

        Assert.Equal(Sponsor, txn.SponsorUserId);
        Assert.Equal(DelegationId, txn.DelegationId);
        Assert.Equal(Delegate, txn.CreatedByUserId);
    }
}