using PayGuard.Escrow.Domain;
using PayGuard.Shared.Enums;
using Xunit;

namespace PayGuard.Escrow.Tests;

/// <summary>
/// B-1 (EscrowID_Hardening roadmap): state-machine matrix tests for the Transaction
/// aggregate (spec §21 — "Transitions MUST be validated", e.g. REDEEMED -> REDEEMED
/// must not yield another successful operation).
///
/// The transition map is the domain-level backstop: the union of the F# engine's
/// legal transitions and the governed admin-override paths. These tests pin the
/// matrix itself so a future mutator cannot silently loosen it.
/// </summary>
public class TransactionStateMachineTests
{
    private static Transaction NewAwaitingFunding() =>
        new(Guid.NewGuid(), Guid.NewGuid(), 1000m, "NGN", "state machine test", 14);

    // ── The happy path chains must still compose ───────────────────────────

    [Fact]
    public void Standard_Lifecycle_Chain_Composes()
    {
        var txn = NewAwaitingFunding();
        txn.MarkFunded();
        txn.MarkInProgress();
        txn.MarkDelivered();
        txn.MarkReleased("SETTLE-1");
        txn.MarkPayoutInitiated("TFR-1");
        txn.MarkPayoutSettled();

        Assert.Equal(TransactionStatus.PayoutSettled, txn.Status);
    }

    [Fact]
    public void Refund_Lifecycle_From_Funded_Composes()
    {
        var txn = NewAwaitingFunding();
        txn.MarkFunded();
        txn.MarkRefunded("buyer cancelled after funding");
        txn.MarkPayoutInitiated("TFR-R1");
        txn.MarkPayoutSettled();

        Assert.Equal(TransactionStatus.PayoutSettled, txn.Status);
    }

    [Fact]
    public void Dispute_Lifecycle_Composes()
    {
        var txn = NewAwaitingFunding();
        txn.MarkFunded();
        txn.OpenDispute(Guid.NewGuid());
        txn.MarkUnderReview();
        txn.MarkReleased("RULING-1");

        Assert.Equal(TransactionStatus.Released, txn.Status);
    }

    [Fact]
    public void Admin_Override_Release_From_AwaitingFunding_Composes()
    {
        // Admin override path (RuleOverrideService) — release before funding.
        var txn = NewAwaitingFunding();
        txn.MarkReleased("ADMIN-RLS");

        Assert.Equal(TransactionStatus.Released, txn.Status);
    }

    // ── Terminal states are immutable (§21) ────────────────────────────────

    [Theory]
    [InlineData(TransactionStatus.PayoutSettled)]
    [InlineData(TransactionStatus.PayoutFailed)]
    [InlineData(TransactionStatus.Cancelled)]
    public void Terminal_States_Reject_All_Mutators(TransactionStatus terminalStatus)
    {
        var mutators = new List<Action<Transaction>>
        {
            t => t.MarkFunded(),
            t => t.MarkInProgress(),
            t => t.MarkDelivered(),
            t => t.MarkReleased("X"),
            t => t.MarkRefunded("X"),
            t => t.MarkCancelled("X"),
            t => t.OpenDispute(Guid.NewGuid()),
            t => t.MarkUnderReview(),
            t => t.MarkPayoutInitiated("X"),
        };

        foreach (var mutator in mutators)
        {
            var txn = BuildTransactionIn(terminalStatus);
            var operation = Assert.Throws<InvalidOperationException>(() => mutator(txn));
            Assert.Contains("Illegal transaction state transition", operation.Message);
            Assert.Equal(terminalStatus, txn.Status); // state never corrupted
        }
    }

    [Fact]
    public void PayoutFailed_Cannot_Be_Reconfirmed_Or_Settled()
    {
        var txn = NewAwaitingFunding();
        txn.MarkFunded();
        txn.MarkRefunded("r");
        txn.MarkPayoutInitiated("TFR");
        txn.MarkPayoutFailed("insufficient funds");

        Assert.Throws<InvalidOperationException>(() => txn.MarkPayoutSettled());
        Assert.Equal(TransactionStatus.PayoutFailed, txn.Status);
    }

    // ── Self/duplicate transitions are rejected (spec §21's named example) ─

    [Fact]
    public void MarkFunded_Twice_Throws()
    {
        var txn = NewAwaitingFunding();
        txn.MarkFunded();

        var ex = Assert.Throws<InvalidOperationException>(() => txn.MarkFunded());
        Assert.Contains("Funded -> Funded", ex.Message);
    }

    [Fact]
    public void MarkDelivered_Twice_Throws()
    {
        var txn = NewAwaitingFunding();
        txn.MarkFunded();
        txn.MarkInProgress();
        txn.MarkDelivered();

        Assert.Throws<InvalidOperationException>(() => txn.MarkDelivered());
    }

    [Fact]
    public void MarkReleased_Twice_Throws()
    {
        var txn = NewAwaitingFunding();
        txn.MarkFunded();
        txn.MarkInProgress();
        txn.MarkDelivered();
        txn.MarkReleased("SETTLE-1");

        Assert.Throws<InvalidOperationException>(() => txn.MarkReleased("SETTLE-2"));
    }

    [Fact]
    public void MarkCancelled_Twice_Throws()
    {
        var txn = NewAwaitingFunding();
        txn.MarkCancelled("first cancel");

        Assert.Throws<InvalidOperationException>(() => txn.MarkCancelled("second cancel"));
    }

    [Fact]
    public void OpenDispute_Twice_Throws()
    {
        var txn = NewAwaitingFunding();
        txn.MarkFunded();
        txn.OpenDispute(Guid.NewGuid());

        Assert.Throws<InvalidOperationException>(() => txn.OpenDispute(Guid.NewGuid()));
    }

    // ── Illegal backward transitions are rejected ──────────────────────────

    [Fact]
    public void Funded_Cannot_Go_Back_To_InProgress_Skipping_Delivered()
    {
        var txn = NewAwaitingFunding();
        txn.MarkFunded();

        Assert.Throws<InvalidOperationException>(() => txn.MarkDelivered());
    }

    [Fact]
    public void Released_Cannot_Reenter_InProgress()
    {
        var txn = NewAwaitingFunding();
        txn.MarkFunded();
        txn.MarkInProgress();
        txn.MarkDelivered();
        txn.MarkReleased("S");

        Assert.Throws<InvalidOperationException>(() => txn.MarkInProgress());
    }

    // ── Webhook idempotency: repeated payout confirms are no-ops ───────────

    [Fact]
    public void MarkPayoutSettled_Twice_Is_Idempotent_NoOp()
    {
        // Paystack webhooks may double-deliver; confirming settlement of an
        // already-settled payout must not fail the webhook.
        var txn = NewAwaitingFunding();
        txn.MarkFunded();
        txn.MarkInProgress();
        txn.MarkDelivered();
        txn.MarkReleased("S");
        txn.MarkPayoutInitiated("TFR");
        txn.MarkPayoutSettled();

        txn.MarkPayoutSettled(); // must NOT throw

        Assert.Equal(TransactionStatus.PayoutSettled, txn.Status);
    }

    [Fact]
    public void MarkPayoutFailed_Twice_Is_Idempotent_NoOp()
    {
        var txn = NewAwaitingFunding();
        txn.MarkFunded();
        txn.MarkRefunded("r");
        txn.MarkPayoutInitiated("TFR");
        txn.MarkPayoutFailed("first failure");

        txn.MarkPayoutFailed("second failure"); // must NOT throw

        Assert.Equal(TransactionStatus.PayoutFailed, txn.Status);
    }

    // ── Helpers ────────────────────────────────────────────────────────────

    /// <summary>Builds a transaction legally in the given status via legal chains.</summary>
    private static Transaction BuildTransactionIn(TransactionStatus status)
    {
        var txn = NewAwaitingFunding();
        switch (status)
        {
            case TransactionStatus.PayoutSettled:
                txn.MarkFunded(); txn.MarkInProgress(); txn.MarkDelivered();
                txn.MarkReleased("S"); txn.MarkPayoutInitiated("T"); txn.MarkPayoutSettled();
                break;
            case TransactionStatus.PayoutFailed:
                txn.MarkFunded(); txn.MarkRefunded("r"); txn.MarkPayoutInitiated("T"); txn.MarkPayoutFailed("f");
                break;
            case TransactionStatus.Cancelled:
                txn.MarkCancelled("c");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status), status, "Test builder covers terminal states only");
        }
        return txn;
    }
}
