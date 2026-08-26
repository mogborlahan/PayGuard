module PayGuard.EscrowEngine.Workflows

open System
open PayGuard.EscrowEngine

/// Apply a transition to the current state.
/// Returns Ok(newState) or Error(TransitionError).
let applyTransition (state: EscrowState) (transition: Transition) : Result<EscrowState, TransitionError> =
    match state, transition with
    | Created, Fund amount ->
        Ok(Funded(DateTime.UtcNow, amount))

    | Funded _, StartDelivery ->
        Ok InProgress

    | InProgress, ConfirmDelivery ->
        Ok(Delivered(DateTime.UtcNow))

    | Delivered _, ReleaseFunds ref ->
        Ok(Released(DateTime.UtcNow, ref))

    | Created, Cancel reason ->
        Ok(Cancelled(DateTime.UtcNow))

    | AwaitingFunding, Cancel _ ->
        Ok(Cancelled(DateTime.UtcNow))

    | Funded _, Cancel _ ->
        Ok(Refunded(DateTime.UtcNow, "Cancelled by buyer after funding"))

    | Funded _, Refund reason ->
        Ok(Refunded(DateTime.UtcNow, reason))

    | InProgress, Refund reason ->
        Ok(Refunded(DateTime.UtcNow, reason))

    | Delivered _, Refund reason ->
        Ok(Refunded(DateTime.UtcNow, reason))

    | Disputed _, Refund reason ->
        Ok(Refunded(DateTime.UtcNow, reason))

    | UnderReview, Refund reason ->
        Ok(Refunded(DateTime.UtcNow, reason))

    | Funded _, OpenDispute id ->
        Ok(Disputed(id, DateTime.UtcNow))

    | InProgress, OpenDispute id ->
        Ok(Disputed(id, DateTime.UtcNow))

    | Delivered _, OpenDispute id ->
        Ok(Disputed(id, DateTime.UtcNow))

    | Disputed _, ResolveDispute (ReleaseToSeller ref) ->
        Ok(Released(DateTime.UtcNow, ref))

    | Disputed _, ResolveDispute (RefundToBuyer reason) ->
        Ok(Refunded(DateTime.UtcNow, reason))

    | Disputed _, _ ->
        Error(InvalidTransition(state.ToString(), transition.ToString()))

    | Created, OpenDispute _ ->
        Error(MissingRequirement "Transaction must be funded before disputing")

    | AwaitingFunding, Fund amount ->
        Ok(Funded(DateTime.UtcNow, amount))

    | AwaitingFunding, _ ->
        Error(InvalidTransition(state.ToString(), transition.ToString()))

    // Payout state transitions (§3 spec — payout follows release/refund)
    | Released _, InitiatePayout ->
        Ok(PayoutInitiated("", DateTime.UtcNow))

    | PayoutInitiated _, ConfirmPayoutSettled ->
        Ok(PayoutSettled(DateTime.UtcNow))

    | PayoutInitiated _, ConfirmPayoutFailed reason ->
        Ok(PayoutFailed(DateTime.UtcNow, reason))

    // Refund can also go through direct refund (if not yet funded) or payout (if funded)
    | Released _, _ ->
        Error(InvalidTransition(state.ToString(), "terminal state except payout"))

    | PayoutSettled _, _ | PayoutFailed _, _ ->
        Error(InvalidTransition(state.ToString(), "terminal payout state"))

    | Refunded _, _ | Cancelled _, _ ->
        Error(InvalidTransition(state.ToString(), "terminal state"))

    | _, _ ->
        Error(InvalidTransition(state.ToString(), transition.ToString()))

/// Get all valid next states from the current state.
let nextStates (state: EscrowState) : EscrowState list =
    match state with
    | Created ->
        [ AwaitingFunding; Cancelled(DateTime.UtcNow) ]
    | AwaitingFunding ->
        [ Funded(DateTime.UtcNow, 0m); Cancelled(DateTime.UtcNow) ]
    | Funded _ ->
        [ InProgress; Disputed(Guid.Empty, DateTime.UtcNow); Refunded(DateTime.UtcNow, "") ]
    | InProgress ->
        [ Delivered(DateTime.UtcNow); Disputed(Guid.Empty, DateTime.UtcNow) ]
    | Delivered _ ->
        [ Released(DateTime.UtcNow, ""); Disputed(Guid.Empty, DateTime.UtcNow) ]
    | Disputed _ ->
        [ UnderReview ]
    | UnderReview ->
        [ Released(DateTime.UtcNow, ""); Refunded(DateTime.UtcNow, "") ]
    | Released _ ->
        [ PayoutInitiated("", DateTime.UtcNow) ]
    | PayoutInitiated _ ->
        [ PayoutSettled(DateTime.UtcNow); PayoutFailed(DateTime.UtcNow, "") ]
    | PayoutSettled _ | PayoutFailed _ | Refunded _ | Cancelled _ ->
        []

/// Check if a transition is valid without applying it.
let canTransition (state: EscrowState) (transition: Transition) : bool =
    match applyTransition state transition with
    | Ok _ -> true
    | Error _ -> false

// ----- C#-friendly API -----

/// Maps TransactionStatus enum to EscrowState (without payloads for pattern matching).
let statusCodeToState (code: int) : EscrowState =
    match code with
    | 0 -> Created
    | 1 -> AwaitingFunding
    | 2 -> Funded(DateTime.MinValue, 0m)
    | 3 -> InProgress
    | 4 -> Delivered(DateTime.MinValue)
    | 5 -> Disputed(Guid.Empty, DateTime.MinValue)
    | 6 -> UnderReview
    | 7 -> Released(DateTime.MinValue, "")
    | 8 -> Refunded(DateTime.MinValue, "")
    | 9 -> Cancelled(DateTime.MinValue)
    | 10 -> PayoutInitiated("", DateTime.MinValue)
    | 11 -> PayoutSettled(DateTime.MinValue)
    | 12 -> PayoutFailed(DateTime.MinValue, "")
    | _ -> Created

/// Maps a transition name and optional parameters to a Transition.
let parseTransition (name: string) (amount: decimal) (disputeId: Guid) (settlementRef: string) : Transition =
    match name with
    | "fund" -> Fund amount
    | "start_delivery" -> StartDelivery
    | "confirm_delivery" -> ConfirmDelivery
    | "release" -> ReleaseFunds settlementRef
    | "refund" -> Refund settlementRef
    | "cancel" -> Cancel settlementRef
    | "dispute" -> OpenDispute disputeId
    | "resolve_seller" -> ResolveDispute(ReleaseToSeller settlementRef)
    | "resolve_buyer" -> ResolveDispute(RefundToBuyer settlementRef)
    | "initiate_payout" -> InitiatePayout
    | "confirm_payout_settled" -> ConfirmPayoutSettled
    | "confirm_payout_failed" -> ConfirmPayoutFailed settlementRef
    | _ -> Cancel "unknown"

/// C#-friendly: applies a transition given a status code and transition name.
/// Returns Ok(newStatusCode) or Error(errorMessage).
let applyTransitionByCode (statusCode: int) (transitionName: string) (amount: decimal) (disputeId: Guid) (settlementRef: string) : Result<int, string> =
    let state = statusCodeToState statusCode
    let transition = parseTransition transitionName amount disputeId settlementRef

    match applyTransition state transition with
    | Ok newState ->
        let newCode =
            match newState with
            | Created -> 0 | AwaitingFunding -> 1 | Funded _ -> 2
            | InProgress -> 3 | Delivered _ -> 4 | Disputed _ -> 5
            | UnderReview -> 6 | Released _ -> 7 | Refunded _ -> 8
            | Cancelled _ -> 9 | PayoutInitiated _ -> 10
            | PayoutSettled _ -> 11 | PayoutFailed _ -> 12
        Ok newCode
    | Error err ->
        let msg =
            match err with
            | InvalidTransition(s, t) -> sprintf "Cannot transition from %s with %s" s t
            | DuplicateOperation d -> sprintf "Duplicate operation: %s" d
            | MissingRequirement m -> m
        Error msg

/// Maps a state to its user-facing headline status.
/// Payout states are ONLY ever reached from Released in this machine (webhook-driven
/// InitiatePayout -> ConfirmPayoutSettled / ConfirmPayoutFailed), so they must always
/// surface as "Released" — webhook events can never regress the headline. Refund
/// payouts are initiated outside this machine (there is no InitiatePayout from
/// Refunded), so Refunded always surfaces as "Refunded".
/// Note: delivery-driven "Dispatched" is layered on top by the C# read layer, which
/// knows about delivery records; this function is purely the state machine's view.
let displayStatus (state: EscrowState) : string =
    match state with
    | Released _ | PayoutInitiated _ | PayoutSettled _ | PayoutFailed _ -> "Released"
    | Refunded _ -> "Refunded"
    | Cancelled _ -> "Cancelled"
    | Disputed _ -> "Disputed"
    | UnderReview -> "UnderReview"
    | Delivered _ -> "Delivered"
    | InProgress -> "InProgress"
    | Funded _ -> "Funded"
    | AwaitingFunding -> "AwaitingFunding"
    | Created -> "Created"

/// C#-friendly: returns the user-facing headline status for a TransactionStatus code.
/// e.g. 7 (Released), 10-12 (payout states) -> "Released"; 8 -> "Refunded"; 9 -> "Cancelled".
/// Unknown/future codes surface as "Status(<code>)" rather than silently collapsing to a
/// valid headline (statusCodeToState's `_ -> Created` guard default is fine for transition
/// validation but would be a lie for display).
let displayStatusByCode (statusCode: int) : string =
    match statusCode with
    | 0 | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 | 11 | 12 -> displayStatus (statusCodeToState statusCode)
    | _ -> sprintf "Status(%d)" statusCode
