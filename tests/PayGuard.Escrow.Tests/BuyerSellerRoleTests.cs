using PayGuard.Escrow.Domain;

namespace PayGuard.Escrow.Tests;

/// <summary>
/// Spec Test 1 — Buyer/seller switching (§2, §42): User A is the buyer in
/// Transaction 1 and the seller in Transaction 2. Expected: SAME user identity,
/// SAME escrow identity, DIFFERENT transaction role.
///
/// Buyer and seller are transaction-scoped roles over one identity space — there
/// is exactly one identity column set per participant (BuyerId/SellerId are plain
/// user Guids, not separate role-scoped identities), so the same Guid can appear
/// on either side of different transactions by construction. These tests pin that
/// property so schema drift cannot silently reintroduce role-separated identities
/// (roadmap F-4: explicit coverage of a by-construction guarantee).
/// </summary>
public class BuyerSellerRoleTests
{
    private static readonly Guid UserA = Guid.NewGuid();
    private static readonly Guid Counterparty = Guid.NewGuid();

    [Fact]
    public void SameUser_IsBuyerInOneTransaction_AndSellerInAnother()
    {
        // Transaction 1: User A buys from Counterparty.
        var txn1 = new Transaction(UserA, Counterparty, 150_000m, "NGN", "User A buys", 7);

        // Transaction 2: User A sells to Counterparty — roles swapped, identity unchanged.
        var txn2 = new Transaction(Counterparty, UserA, 85_000m, "NGN", "User A sells", 7);

        Assert.Equal(UserA, txn1.BuyerId);
        Assert.Equal(UserA, txn2.SellerId);
        Assert.Equal(Counterparty, txn1.SellerId);
        Assert.Equal(Counterparty, txn2.BuyerId);
    }

    [Fact]
    public void RoleSwitch_DoesNotCreateASecondIdentity()
    {
        // The role switch must not mint a new identity: both sides of both
        // transactions resolve to the SAME two user Guids — no per-role identity
        // columns exist to drift apart (§2: roles, not identities).
        var txn1 = new Transaction(UserA, Counterparty, 150_000m, "NGN", "t1", 7);
        var txn2 = new Transaction(Counterparty, UserA, 85_000m, "NGN", "t2", 7);

        var allParticipantIds = new[]
        {
            txn1.BuyerId, txn1.SellerId,
            txn2.BuyerId, txn2.SellerId,
        };

        Assert.Equal(2, allParticipantIds.Distinct().Count());
        Assert.Contains(UserA, allParticipantIds);
        Assert.Contains(Counterparty, allParticipantIds);
    }

    [Fact]
    public void TransactionHoldsNoSeparateEscrowIdentityPerRole()
    {
        // The entity has exactly one identity field per participant slot — BuyerId
        // and SellerId — and no buyer-identity/seller-identity split. This is the
        // structural guarantee behind Test 1: the API consumer sees roles, the
        // store sees the same identity space on both sides.
        var idProps = typeof(Transaction)
            .GetProperties()
            .Where(p => p.PropertyType == typeof(Guid))
            .Select(p => p.Name)
            .Where(n => n.Contains("Buyer") || n.Contains("Seller"))
            .ToList();

        // BuyerId + SellerId (+ the D-3 sponsorship labels, which are a THIRD role —
        // never a participant). No BuyerEscrowIdentityId/SellerEscrowIdentityId split.
        Assert.DoesNotContain(idProps, n => n.Contains("EscrowIdentity"));
        Assert.Contains("BuyerId", idProps);
        Assert.Contains("SellerId", idProps);
    }
}