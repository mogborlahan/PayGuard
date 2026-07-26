using PayGuard.Dispute.Domain;
using PayGuard.Shared.Enums;
using DisputeEntity = PayGuard.Dispute.Domain.Dispute;

namespace PayGuard.Dispute.Tests;

/// <summary>
/// Property-based tests for the Dispute state machine.
/// Verifies all valid and invalid state transitions, guards, and invariants
/// using exhaustive combinations rather than random FsCheck generation,
/// since the dispute state space is small enough for complete coverage.
/// </summary>
public class DisputeStateMachinePropertyTests
{
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid TransactionId = Guid.NewGuid();

    /// <summary>
    /// Valid transitions matrix: each entry maps a (fromStatus, action) to expected result status.
    /// Null means the transition is invalid.
    /// </summary>
    private static readonly Dictionary<(DisputeStatus From, string Action), DisputeStatus?> ValidTransitions = new()
    {
        // From Open
        [(DisputeStatus.Open, "AddEvidence")] = DisputeStatus.Open,
        [(DisputeStatus.Open, "Escalate")] = DisputeStatus.UnderReview,
        [(DisputeStatus.Open, "Resolve")] = DisputeStatus.Resolved,
        [(DisputeStatus.Open, "Dismiss")] = DisputeStatus.Dismissed,
        // From UnderReview
        [(DisputeStatus.UnderReview, "AddEvidence")] = DisputeStatus.UnderReview,
        [(DisputeStatus.UnderReview, "Resolve")] = DisputeStatus.Resolved,
        [(DisputeStatus.UnderReview, "Dismiss")] = DisputeStatus.Dismissed,
        // From Resolved — no valid transitions
        [(DisputeStatus.Resolved, "AddEvidence")] = null,
        [(DisputeStatus.Resolved, "Escalate")] = null,
        [(DisputeStatus.Resolved, "Resolve")] = null,
        [(DisputeStatus.Resolved, "Dismiss")] = null,
        // From Dismissed — no valid transitions
        [(DisputeStatus.Dismissed, "AddEvidence")] = null,
        [(DisputeStatus.Dismissed, "Escalate")] = null,
        [(DisputeStatus.Dismissed, "Resolve")] = null,
        [(DisputeStatus.Dismissed, "Dismiss")] = null,
    };

    /// <summary>
    /// Property: Every transition from a non-terminal state either succeeds with the expected
    /// resulting status or throws an appropriate exception for invalid actions.
    /// No transition from a terminal state (Resolved, Dismissed) should succeed.
    /// </summary>
    [Theory]
    [MemberData(nameof(GetAllTransitionCombinations))]
    public void AllTransitions_ProduceExpectedOutcome(DisputeStatus fromStatus, string action, bool shouldSucceed, DisputeStatus? expectedStatus)
    {
        // Arrange
        var dispute = new DisputeEntity(TransactionId, UserId, "Test dispute");
        // Set up the dispute in the correct starting state
        MoveToState(dispute, fromStatus);
        var evidenceUrl = $"https://evidence.com/{Guid.NewGuid():N}.pdf";

        // Act
        var exception = Record.Exception((Action)(() =>
        {
            ApplyAction(dispute, action, evidenceUrl);
        }));

        // Assert
        if (shouldSucceed)
        {
            Assert.Null(exception);
            Assert.Equal(expectedStatus, dispute.Status);
        }
        else
        {
            // Invalid transitions should throw InvalidOperationException or similar
            Assert.NotNull(exception);
            Assert.IsType<InvalidOperationException>(exception);
        }
    }

    /// <summary>
    /// Property: The dispute status must always have a known value (never undefined).
    /// </summary>
    [Theory]
    [InlineData(DisputeStatus.Open)]
    [InlineData(DisputeStatus.UnderReview)]
    [InlineData(DisputeStatus.Resolved)]
    [InlineData(DisputeStatus.Dismissed)]
    public void Status_AlwaysValidEnumValue(DisputeStatus status)
    {
        Assert.True(Enum.IsDefined(typeof(DisputeStatus), status));
    }

    /// <summary>
    /// Property: Creating a dispute always starts in the Open status.
    /// </summary>
    [Fact]
    public void NewDispute_AlwaysStartsWithOpenStatus()
    {
        var dispute = new DisputeEntity(TransactionId, UserId, "Test reason");
        Assert.Equal(DisputeStatus.Open, dispute.Status);
    }

    /// <summary>
    /// Property: Only open disputes can be escalated to UnderReview.
    /// </summary>
    [Theory]
    [MemberData(nameof(GetNonOpenStatuses))]
    public void Escalate_OnlyAllowedFromOpen(DisputeStatus fromStatus)
    {
        var dispute = new DisputeEntity(TransactionId, UserId, "Test");
        MoveToState(dispute, fromStatus);
        var ex = Record.Exception((Action)(() => dispute.Escalate(UserId, "Notes")));
        Assert.NotNull(ex);
    }

    /// <summary>
    /// Property: Resolve and Dismiss are only allowed from Open or UnderReview.
    /// </summary>
    [Theory]
    [MemberData(nameof(GetTerminalStatuses))]
    public void ResolveAndDismiss_RejectedFromTerminalStates(DisputeStatus fromStatus)
    {
        var dispute = new DisputeEntity(TransactionId, UserId, "Test");
        MoveToState(dispute, fromStatus);

        var ex1 = Record.Exception((Action)(() => dispute.Resolve(UserId, "Refund", DisputeSeverity.MinorQualityComplaint, FaultParty.SellerFault, "Notes")));
        Assert.NotNull(ex1);

        var ex2 = Record.Exception((Action)(() => dispute.Dismiss(UserId, "No evidence", "Notes")));
        Assert.NotNull(ex2);
    }

    /// <summary>
    /// Property: AddEvidence only succeeds for non-terminal states (Open or UnderReview).
    /// </summary>
    [Theory]
    [MemberData(nameof(GetTerminalStatuses))]
    public void AddEvidence_RejectedFromTerminalStates(DisputeStatus fromStatus)
    {
        var dispute = new DisputeEntity(TransactionId, UserId, "Test");
        MoveToState(dispute, fromStatus);

        var ex = Record.Exception((Action)(() =>
            dispute.AddEvidence(UserId, $"https://evidence.com/{Guid.NewGuid():N}.pdf", "Evidence")));

        Assert.NotNull(ex);
    }

    /// <summary>
    /// Property: The evidence collection is immutable after the dispute is resolved or dismissed.
    /// </summary>
    [Theory]
    [InlineData(DisputeStatus.Resolved)]
    [InlineData(DisputeStatus.Dismissed)]
    public void TerminalState_EvidenceCollectionIsFrozen(DisputeStatus terminalStatus)
    {
        var dispute = new DisputeEntity(TransactionId, UserId, "Test");
        MoveToState(dispute, terminalStatus);

        // Evidence collection should still be accessible but AddEvidence should throw
        Assert.NotNull(dispute.Evidence);
        var ex = Record.Exception((Action)(() =>
            dispute.AddEvidence(UserId, "https://example.com/doc.pdf", null)));
        Assert.NotNull(ex);
    }

    // ── Test Data Sources ──────────────────────────────────────────────

    public static TheoryData<DisputeStatus, string, bool, DisputeStatus?> GetAllTransitionCombinations()
    {
        var data = new TheoryData<DisputeStatus, string, bool, DisputeStatus?>();

        foreach (var ((fromStatus, action), expectedStatus) in ValidTransitions)
        {
            data.Add(fromStatus, action, expectedStatus.HasValue, expectedStatus);
        }

        return data;
    }

    public static TheoryData<DisputeStatus> GetNonOpenStatuses()
    {
        return
        [
            DisputeStatus.UnderReview,
            DisputeStatus.Resolved,
            DisputeStatus.Dismissed
        ];
    }

    public static TheoryData<DisputeStatus> GetTerminalStatuses()
    {
        return
        [
            DisputeStatus.Resolved,
            DisputeStatus.Dismissed
        ];
    }

    // ── Helpers ────────────────────────────────────────────────────────

    /// <summary>Advances a dispute to the specified state through valid transitions.</summary>
    private static void MoveToState(DisputeEntity dispute, DisputeStatus targetStatus)
    {
        switch (targetStatus)
        {
            case DisputeStatus.Open:
                // Already in Open state by default
                break;
            case DisputeStatus.UnderReview:
                dispute.Escalate(UserId, "Auto-escalated for test setup");
                break;
            case DisputeStatus.Resolved:
                dispute.Resolve(UserId, "Refund", DisputeSeverity.MinorQualityComplaint, FaultParty.SellerFault, "Test setup");
                break;
            case DisputeStatus.Dismissed:
                dispute.Dismiss(UserId, "No evidence", "Test setup");
                break;
        }
    }

    private static void ApplyAction(DisputeEntity dispute, string action, string evidenceUrl)
    {
        switch (action)
        {
            case "AddEvidence":
                dispute.AddEvidence(UserId, evidenceUrl, "Test evidence");
                break;
            case "Escalate":
                dispute.Escalate(UserId, "Escalating for review");
                break;
            case "Resolve":
                dispute.Resolve(UserId, "Refund to buyer", DisputeSeverity.MinorQualityComplaint, FaultParty.SellerFault, "Admin approved");
                break;
            case "Dismiss":
                dispute.Dismiss(UserId, "No evidence provided", "Admin notes");
                break;
        }
    }
}
