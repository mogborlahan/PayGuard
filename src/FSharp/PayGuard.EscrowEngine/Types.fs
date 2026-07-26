namespace PayGuard.EscrowEngine

/// Valid states of an escrow transaction.
/// Discriminated unions make invalid states unrepresentable.
/// e.g. Released && Funded = false is impossible at compile time.
type EscrowState =
    | Created
    | AwaitingFunding
    | Funded of fundedAt: System.DateTime * amount: decimal
    | InProgress
    | Delivered of confirmedAt: System.DateTime
    | Disputed of disputeId: System.Guid * openedAt: System.DateTime
    | UnderReview
    | Released of releasedAt: System.DateTime * settlementRef: string
    | PayoutInitiated of transferRef: string * initiatedAt: System.DateTime
    | PayoutSettled of settledAt: System.DateTime
    | PayoutFailed of failedAt: System.DateTime * reason: string
    | Refunded of refundedAt: System.DateTime * reason: string
    | Cancelled of cancelledAt: System.DateTime

/// Allowed transitions between states.
type Transition =
    | Fund of amount: decimal
    | StartDelivery
    | ConfirmDelivery
    | ReleaseFunds of settlementRef: string
    | Refund of reason: string
    | Cancel of reason: string
    | OpenDispute of disputeId: System.Guid
    | ResolveDispute of resolution: DisputeResolution
    // Payout transitions (§3): follow release/refund — webhook-driven
    | InitiatePayout
    | ConfirmPayoutSettled
    | ConfirmPayoutFailed of reason: string

and DisputeResolution =
    | ReleaseToSeller of settlementRef: string
    | RefundToBuyer of reason: string

/// Errors that can occur during a transition.
type TransitionError =
    | InvalidTransition of currentState: string * transition: string
    | DuplicateOperation of details: string
    | MissingRequirement of details: string
