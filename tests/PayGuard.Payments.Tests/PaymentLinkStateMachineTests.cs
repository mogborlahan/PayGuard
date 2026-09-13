using PayGuard.Payments.Domain;
using Xunit;

namespace PayGuard.Payments.Tests;

/// <summary>
/// B-1 (EscrowID_Hardening roadmap): state-machine matrix tests for the PaymentLink
/// aggregate (spec §21 — spent credentials must never be resurrectable; the
/// "REDEEMED -> REDEEMED" class of replay must be unrepresentable).
/// </summary>
public class PaymentLinkStateMachineTests
{
    private static PaymentLink NewActiveLink() =>
        new(Guid.NewGuid(), "State machine link", "A link exercised across its state matrix", "Electronics",
            1, 1000m, "NGN", DateTime.UtcNow.AddDays(7), 48);

    // ── Legal transitions compose ──────────────────────────────────────────

    [Fact]
    public void Active_To_Used_Composes()
    {
        var link = NewActiveLink();
        link.MarkRedeemed(Guid.NewGuid(), Guid.NewGuid());

        Assert.Equal(PaymentLinkStatus.Used, link.Status);
    }

    [Fact]
    public void Active_To_Revoked_ByRotation_Composes()
    {
        var link = NewActiveLink();
        link.Revoke();

        Assert.Equal(PaymentLinkStatus.Revoked, link.Status);
    }

    [Fact]
    public void Used_To_Cancelled_WhenTransactionCancelled_Composes()
    {
        // CancelLinkByTransactionAsync: a redeemed-but-unpaid link dies with its
        // escrow transaction.
        var link = NewActiveLink();
        link.MarkRedeemed(Guid.NewGuid(), Guid.NewGuid());
        link.Cancel();

        Assert.Equal(PaymentLinkStatus.Cancelled, link.Status);
    }

    [Fact]
    public void Expired_To_Cancelled_Cleanup_Composes()
    {
        var link = NewActiveLink();
        link.MarkExpired();
        link.Cancel(); // seller/admin cleanup of a dead link

        Assert.Equal(PaymentLinkStatus.Cancelled, link.Status);
    }

    // ── Spent credentials can never resurrect (§21/§23) ────────────────────

    [Theory]
    [InlineData(PaymentLinkStatus.Used)]
    [InlineData(PaymentLinkStatus.Expired)]
    [InlineData(PaymentLinkStatus.Cancelled)]
    [InlineData(PaymentLinkStatus.Revoked)]
    public void NonActive_Links_Cannot_Be_Redeemed(PaymentLinkStatus status)
    {
        var link = BuildLinkIn(status);

        var ex = Assert.Throws<InvalidOperationException>(() => link.MarkRedeemed(Guid.NewGuid(), Guid.NewGuid()));
        Assert.Contains("Illegal payment-link state transition", ex.Message);
        Assert.Equal(status, link.Status); // state never corrupted
    }

    [Fact]
    public void Cancelled_Link_Cannot_Be_Revoked_Or_Expired()
    {
        var link = NewActiveLink();
        link.Cancel();

        // Revoke()'s historical guard no-ops on non-Active links (terminal states
        // untouched, §7.4); MarkExpired on a Cancelled link throws via the matrix.
        link.Revoke(); // no-op
        Assert.Throws<InvalidOperationException>(() => link.MarkExpired());
        link.Cancel(); // idempotent no-op
        Assert.Equal(PaymentLinkStatus.Cancelled, link.Status);
    }

    [Fact]
    public void Revoked_Link_Cannot_Be_Redeemed_Or_Extended_Legally()
    {
        var link = NewActiveLink();
        link.Revoke();

        Assert.Throws<InvalidOperationException>(() => link.MarkRedeemed(Guid.NewGuid(), Guid.NewGuid()));
        Assert.Equal(PaymentLinkStatus.Revoked, link.Status);
    }

    // ── Idempotent cancel (re-cancel is a no-op, not an error) ─────────────

    [Fact]
    public void Cancel_Twice_Is_Idempotent_NoOp()
    {
        var link = NewActiveLink();
        link.Cancel();
        link.Cancel(); // must NOT throw

        Assert.Equal(PaymentLinkStatus.Cancelled, link.Status);
    }

    [Fact]
    public void Revoke_On_Terminal_Link_Is_NoOp()
    {
        // Revoke() keeps its historical guard: terminal states are untouched (§7.4).
        var used = NewActiveLink();
        used.MarkRedeemed(Guid.NewGuid(), Guid.NewGuid());
        used.Revoke();
        Assert.Equal(PaymentLinkStatus.Used, used.Status);

        var cancelled = NewActiveLink();
        cancelled.Cancel();
        cancelled.Revoke();
        Assert.Equal(PaymentLinkStatus.Cancelled, cancelled.Status);
    }

    // ── Redeemed then cancelled: paid links must never cancel ──────────────

    [Fact]
    public void Used_Link_Then_Cancel_Then_Cannot_Redeem_Again()
    {
        // The replay path: a redeemed-then-cancelled link can never be redeemed
        // again by either the original or a new buyer.
        var link = NewActiveLink();
        var originalBuyer = Guid.NewGuid();
        link.MarkRedeemed(originalBuyer, Guid.NewGuid());
        link.Cancel();

        var ex = Assert.Throws<InvalidOperationException>(() => link.MarkRedeemed(Guid.NewGuid(), Guid.NewGuid()));
        Assert.Contains("Cancelled -> Used", ex.Message);
        Assert.Equal(originalBuyer, link.BuyerUserId); // original claim intact
    }

    // ── Helpers ────────────────────────────────────────────────────────────

    private static PaymentLink BuildLinkIn(PaymentLinkStatus status)
    {
        var link = NewActiveLink();
        switch (status)
        {
            case PaymentLinkStatus.Used:
                link.MarkRedeemed(Guid.NewGuid(), Guid.NewGuid());
                break;
            case PaymentLinkStatus.Expired:
                link.MarkExpired();
                break;
            case PaymentLinkStatus.Cancelled:
                link.Cancel();
                break;
            case PaymentLinkStatus.Revoked:
                link.Revoke();
                break;
        }
        return link;
    }
}
