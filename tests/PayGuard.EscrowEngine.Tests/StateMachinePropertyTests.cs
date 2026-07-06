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

    private static void AssertTransition(int statusCode, string transitionName, int expectedStatusCode)
    {
        var result = Workflows.applyTransitionByCode(
            statusCode, transitionName, 100m, Guid.NewGuid(), "SETTLE-1");

        Assert.True(result.IsOk,
            $"Transition '{transitionName}' from state {statusCode} failed: {result.ErrorValue}");
        Assert.Equal(expectedStatusCode, result.ResultValue);
    }
}
