using FsCheck.Xunit;
using PayGuard.Shared.Enums;

namespace PayGuard.EscrowEngine.Tests;

/// <summary>
/// Property-based tests for the F# escrow state machine using FsCheck.
/// These verify invariants over random transition sequences to catch
/// edge cases that unit tests might miss.
///
/// Uses the simple parameter-based [Property] approach where FsCheck
/// automatically generates random values for method parameters.
/// </summary>
public class StateMachinePropertyTests
{
    /// <summary>
    /// The state machine should never throw an exception for any valid status code 0-9.
    /// </summary>
    [Property]
    public void ApplyTransition_NeverThrows_ForAnyValidStatusCode(int statusCode)
    {
        // Filter: only status codes 0-9 are valid
        if (statusCode is < 0 or > 9)
            return;

        try
        {
            var result = Workflows.applyTransitionByCode(
                statusCode, "cancel", 100m, Guid.NewGuid(), "test-ref");
            // Result should always be Ok or Error, never throw
            Assert.True(true);
        }
        catch (Exception ex)
        {
            Assert.Fail($"ApplyTransition threw: {ex.Message}");
        }
    }

    /// <summary>
    /// Terminal states (Released=7, Refunded=8, Cancelled=9) must reject ALL transitions.
    /// </summary>
    [Property]
    public void TerminalStates_RejectAllTransitions(int statusCode, string transition)
    {
        // Only test terminal states
        if (statusCode is not (7 or 8 or 9))
            return;

        // Only test valid transition names
        var validTransitions = new[] { "fund", "start_delivery", "confirm_delivery",
            "release", "refund", "cancel", "dispute", "resolve_seller", "resolve_buyer" };
        if (!validTransitions.Contains(transition))
            return;

        var result = Workflows.applyTransitionByCode(
            statusCode, transition, 100m, Guid.NewGuid(), "ref");

        Assert.True(result.IsError,
            $"Terminal state {statusCode} should reject '{transition}'");
    }

    /// <summary>
    /// From Created state (0), only "fund" and "cancel" transitions are valid.
    /// Note: the F# parseTransition function has a catch-all that maps unknown
    /// strings to Cancel, so all unknown transition names are treated as Cancel.
    /// This test only checks the 9 known transition names.
    /// </summary>
    [Fact]
    public void CreatedState_OnlyAcceptsFundAndCancel()
    {
        var transitions = new Dictionary<string, bool>
        {
            // Valid transitions from Created
            ["fund"] = true,
            ["cancel"] = true,
            // Invalid transitions from Created
            ["start_delivery"] = false,
            ["confirm_delivery"] = false,
            ["release"] = false,
            ["refund"] = false,
            ["dispute"] = false,
            ["resolve_seller"] = false,
            ["resolve_buyer"] = false
        };

        foreach (var (transition, expectedToSucceed) in transitions)
        {
            var result = Workflows.applyTransitionByCode(
                0, transition, 100m, Guid.NewGuid(), "ref");

            if (expectedToSucceed)
                Assert.True(result.IsOk, $"Created should accept '{transition}'");
            else
                Assert.True(result.IsError, $"Created should reject '{transition}'");
        }
    }

    /// <summary>
    /// From Created (0) or AwaitingFunding (1), a fund transition with a positive amount
    /// should always succeed and result in Funded (2).
    /// </summary>
    [Property]
    public void FundFromNonTerminalStates_Succeeds(int statusCode)
    {
        // Only Created or AwaitingFunding
        if (statusCode is not (0 or 1))
            return;

        var result = Workflows.applyTransitionByCode(
            statusCode, "fund", 100m, Guid.Empty, "");

        Assert.True(result.IsOk,
            $"Fund from state {statusCode} should succeed");
        Assert.Equal((int)TransactionStatus.Funded, result.ResultValue);
    }

    /// <summary>
    /// The full happy path should always succeed.
    /// </summary>
    [Fact]
    public void FullHappyPath_AlwaysSucceeds()
    {
        AssertTransition((int)TransactionStatus.Created, "fund", (int)TransactionStatus.Funded);
        AssertTransition((int)TransactionStatus.Funded, "start_delivery", (int)TransactionStatus.InProgress);
        AssertTransition((int)TransactionStatus.InProgress, "confirm_delivery", (int)TransactionStatus.Delivered);
        AssertTransition((int)TransactionStatus.Delivered, "release", (int)TransactionStatus.Released);
    }

    /// <summary>
    /// All active states support the refund transition.
    /// </summary>
    [Fact]
    public void AllActiveStates_SupportRefund()
    {
        var activeStates = new[]
        {
            (int)TransactionStatus.Funded,
            (int)TransactionStatus.InProgress,
            (int)TransactionStatus.Delivered,
            (int)TransactionStatus.Disputed,
            (int)TransactionStatus.UnderReview
        };

        foreach (var status in activeStates)
            AssertTransition(status, "refund", (int)TransactionStatus.Refunded);
    }

    /// <summary>
    /// The dispute lifecycle: Funded → Disputed → Resolved (Released or Refunded).
    /// </summary>
    [Fact]
    public void DisputeLifecycle_ResolvesCorrectly()
    {
        // Start from Funded, open a dispute
        var disputeId = Guid.NewGuid();
        var disputed = Workflows.applyTransitionByCode(
            (int)TransactionStatus.Funded, "dispute", 100m, disputeId, "");

        Assert.True(disputed.IsOk);
        Assert.Equal((int)TransactionStatus.Disputed, disputed.ResultValue);

        // Resolve for seller → Released
        AssertTransition(
            (int)TransactionStatus.Disputed, "resolve_seller",
            (int)TransactionStatus.Released);

        // Resolve for buyer → Refunded
        AssertTransition(
            (int)TransactionStatus.Disputed, "resolve_buyer",
            (int)TransactionStatus.Refunded);
    }

    /// <summary>
    /// States that can transition to Disputed: Funded, InProgress, Delivered.
    /// </summary>
    [Fact]
    public void OnlyActiveStates_CanOpenDispute()
    {
        // Should succeed from active states
        AssertTransition((int)TransactionStatus.Funded, "dispute", (int)TransactionStatus.Disputed);
        AssertTransition((int)TransactionStatus.InProgress, "dispute", (int)TransactionStatus.Disputed);
        AssertTransition((int)TransactionStatus.Delivered, "dispute", (int)TransactionStatus.Disputed);

        // Should fail from terminal states
        var result = Workflows.applyTransitionByCode(
            (int)TransactionStatus.Released, "dispute", 100m, Guid.NewGuid(), "");
        Assert.True(result.IsError);
    }

    // ── DisplayStatus (headline) mapping ──────────────────────────────────────
    // The F# state machine is the single source of truth for the state → headline
    // mapping. The critical invariant: webhook-driven payout states (which are only
    // reachable from Released) must ALWAYS surface as "Released" — never regressing
    // the released headline, even after ConfirmPayoutSettled / ConfirmPayoutFailed.

    /// <summary>
    /// Released (7) and every payout state (10-12) must surface as "Released".
    /// </summary>
    [Fact]
    public void DisplayStatus_ReleasedAndPayoutStates_SurfaceAsReleased()
    {
        foreach (var code in new[]
        {
            (int)TransactionStatus.Released,
            (int)TransactionStatus.PayoutInitiated,
            (int)TransactionStatus.PayoutSettled,
            (int)TransactionStatus.PayoutFailed
        })
        {
            Assert.Equal("Released", Workflows.displayStatusByCode(code));
        }
    }

    /// <summary>
    /// Refunded (8) and Cancelled (9) surface as themselves and can never be
    /// regressed by a payout event (the machine has no transitions out of them).
    /// </summary>
    [Fact]
    public void DisplayStatus_RefundedAndCancelled_SurfaceAsThemselves()
    {
        Assert.Equal("Refunded", Workflows.displayStatusByCode((int)TransactionStatus.Refunded));
        Assert.Equal("Cancelled", Workflows.displayStatusByCode((int)TransactionStatus.Cancelled));
    }

    /// <summary>
    /// All active/pre-terminal states pass through as their own name.
    /// </summary>
    [Fact]
    public void DisplayStatus_ActiveStates_PassThrough()
    {
        Assert.Equal("Created", Workflows.displayStatusByCode((int)TransactionStatus.Created));
        Assert.Equal("AwaitingFunding", Workflows.displayStatusByCode((int)TransactionStatus.AwaitingFunding));
        Assert.Equal("Funded", Workflows.displayStatusByCode((int)TransactionStatus.Funded));
        Assert.Equal("InProgress", Workflows.displayStatusByCode((int)TransactionStatus.InProgress));
        Assert.Equal("Delivered", Workflows.displayStatusByCode((int)TransactionStatus.Delivered));
        Assert.Equal("Disputed", Workflows.displayStatusByCode((int)TransactionStatus.Disputed));
        Assert.Equal("UnderReview", Workflows.displayStatusByCode((int)TransactionStatus.UnderReview));
    }

    /// <summary>
    /// Property: for Released and every webhook-reachable payout state,
    /// the headline is always "Released" — payout events never regress it.
    /// </summary>
    [Property]
    public void ReleasedLineage_NeverRegressesHeadline(int statusCode)
    {
        // Released (7) + payout states (10-12) are the whole released lineage.
        // Refunded (8) and Cancelled (9) are separate terminal headlines.
        if (statusCode is not (7 or 10 or 11 or 12))
            return;

        Assert.Equal("Released", Workflows.displayStatusByCode(statusCode));
    }

    /// <summary>
    /// An unknown/future status code must never silently surface as a valid
    /// headline (e.g. the statusCodeToState `_ -> Created` guard default) —
    /// it should surface as "Status(&lt;code&gt;)" so a wrong label is impossible.
    /// </summary>
    [Property]
    public void UnknownStatusCode_NeverSurfacesAsValidHeadline(int statusCode)
    {
        if (statusCode is >= 0 and <= 12)
            return;

        Assert.Equal($"Status({statusCode})", Workflows.displayStatusByCode(statusCode));
    }

    /// <summary>
    /// Deterministic walk of the full webhook payout chain from a release:
    /// Released → InitiatePayout → PayoutInitiated → ConfirmPayoutSettled/Failed,
    /// asserting the headline stays "Released" at every step.
    /// </summary>
    [Fact]
    public void FullPayoutWebhookChain_KeepsReleasedHeadline()
    {
        var released = (int)TransactionStatus.Released;
        var initiated = Workflows.applyTransitionByCode(
            released, "initiate_payout", 0m, Guid.Empty, "");
        Assert.True(initiated.IsOk);
        Assert.Equal((int)TransactionStatus.PayoutInitiated, initiated.ResultValue);
        Assert.Equal("Released", Workflows.displayStatusByCode(initiated.ResultValue));

        var settled = Workflows.applyTransitionByCode(
            initiated.ResultValue, "confirm_payout_settled", 0m, Guid.Empty, "");
        Assert.True(settled.IsOk);
        Assert.Equal((int)TransactionStatus.PayoutSettled, settled.ResultValue);
        Assert.Equal("Released", Workflows.displayStatusByCode(settled.ResultValue));

        var failed = Workflows.applyTransitionByCode(
            initiated.ResultValue, "confirm_payout_failed", 0m, Guid.Empty, "bank declined");
        Assert.True(failed.IsOk);
        Assert.Equal((int)TransactionStatus.PayoutFailed, failed.ResultValue);
        Assert.Equal("Released", Workflows.displayStatusByCode(failed.ResultValue));
    }

    private static void AssertTransition(int statusCode, string transitionName, int expectedStatusCode)
    {
        var result = Workflows.applyTransitionByCode(
            statusCode, transitionName, 100m, Guid.NewGuid(), "SETTLE-1");

        Assert.True(result.IsOk,
            $"Transition '{transitionName}' from state {statusCode} failed: {result.ErrorValue}");
        Assert.Equal(expectedStatusCode, result.ResultValue);
    }
}
