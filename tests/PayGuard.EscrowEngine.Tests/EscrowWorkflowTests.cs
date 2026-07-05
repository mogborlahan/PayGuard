using PayGuard.Shared.Enums;

namespace PayGuard.EscrowEngine.Tests;

public class EscrowWorkflowTests
{
    [Fact]
    public void ApplyTransitionByCode_AllowsCreatedToFunded()
    {
        var result = Workflows.applyTransitionByCode((int)TransactionStatus.Created, "fund", 100m, Guid.Empty, "");

        Assert.True(result.IsOk);
        Assert.Equal((int)TransactionStatus.Funded, result.ResultValue);
    }

    [Fact]
    public void ApplyTransitionByCode_AllowsAwaitingFundingToFunded()
    {
        var result = Workflows.applyTransitionByCode((int)TransactionStatus.AwaitingFunding, "fund", 100m, Guid.Empty, "");

        Assert.True(result.IsOk);
        Assert.Equal((int)TransactionStatus.Funded, result.ResultValue);
    }

    [Fact]
    public void ApplyTransitionByCode_FullHappyPath_ReachesReleased()
    {
        AssertTransition((int)TransactionStatus.Created, "fund", (int)TransactionStatus.Funded);
        AssertTransition((int)TransactionStatus.Funded, "start_delivery", (int)TransactionStatus.InProgress);
        AssertTransition((int)TransactionStatus.InProgress, "confirm_delivery", (int)TransactionStatus.Delivered);
        AssertTransition((int)TransactionStatus.Delivered, "release", (int)TransactionStatus.Released);
    }

    [Fact]
    public void ApplyTransitionByCode_CancelsBeforeFunding()
    {
        AssertTransition((int)TransactionStatus.Created, "cancel", (int)TransactionStatus.Cancelled);
        AssertTransition((int)TransactionStatus.AwaitingFunding, "cancel", (int)TransactionStatus.Cancelled);
        AssertTransition((int)TransactionStatus.Funded, "cancel", (int)TransactionStatus.Refunded);
    }

    [Theory]
    [InlineData(TransactionStatus.Funded)]
    [InlineData(TransactionStatus.InProgress)]
    [InlineData(TransactionStatus.Delivered)]
    [InlineData(TransactionStatus.Disputed)]
    [InlineData(TransactionStatus.UnderReview)]
    public void ApplyTransitionByCode_RefundsActiveTransactions(TransactionStatus status)
    {
        AssertTransition((int)status, "refund", (int)TransactionStatus.Refunded);
    }

    [Fact]
    public void ApplyTransitionByCode_ResolvesDisputeForSeller()
    {
        AssertTransition((int)TransactionStatus.Disputed, "resolve_seller", (int)TransactionStatus.Released);
    }

    [Fact]
    public void ApplyTransitionByCode_ResolvesDisputeForBuyer()
    {
        AssertTransition((int)TransactionStatus.Disputed, "resolve_buyer", (int)TransactionStatus.Refunded);
    }

    [Fact]
    public void ApplyTransitionByCode_RejectsInvalidReleaseFromCreated()
    {
        var result = Workflows.applyTransitionByCode((int)TransactionStatus.Created, "release", 0m, Guid.Empty, "SETTLE-1");

        Assert.True(result.IsError);
        Assert.Contains("Cannot transition", result.ErrorValue);
    }

    [Fact]
    public void ApplyTransitionByCode_RejectsTerminalStateTransitions()
    {
        var result = Workflows.applyTransitionByCode((int)TransactionStatus.Released, "cancel", 0m, Guid.Empty, "late cancel");

        Assert.True(result.IsError);
        Assert.Contains("terminal state", result.ErrorValue);
    }

    private static void AssertTransition(int statusCode, string transitionName, int expectedStatusCode)
    {
        var result = Workflows.applyTransitionByCode(statusCode, transitionName, 100m, Guid.NewGuid(), "SETTLE-1");

        Assert.True(result.IsOk, result.ErrorValue);
        Assert.Equal(expectedStatusCode, result.ResultValue);
    }
}
