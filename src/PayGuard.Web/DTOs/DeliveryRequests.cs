namespace PayGuard.Web.DTOs;

/// <summary>
/// Request DTO for submitting dispatch details.
///
/// <c>WarningDisplayed</c> exists because "Dispatch Architecture.txt" §5.4 requires the
/// anti-phishing warning to be logged with a timestamp as audit evidence. It is optional and
/// defaults to false so every shipped client keeps working unchanged; a client that omits it
/// records "the warning was not claimed as shown", which is the honest reading. An audit flag
/// that a client can assert without displaying anything is not evidence of anything.
/// </summary>
public record SubmitDispatchRequest(
    string DispatchType,
    string? RiderOrBusName,
    string? RiderOrBusPhone,
    string? PickupStationName,
    string? PickupStationAddress,
    string? FormalCourierName,
    string? FormalCourierTrackingCode,
    string? HandoffPhotoUrl,
    DateTime? HandoffPhotoTakenAt,
    bool InformalAcknowledged = false,
    bool WarningDisplayed = false,
    string? FormalCourierDeliveryType = null,
    string? FormalCourierDropOffLocation = null);

public record ConfirmDeliveryPinRequest(string Pin);

/// <summary>
/// Request DTO for the two-step dispatch confirmation ("Dispatch" button shown after
/// the dispatch code was verified). No body needed — the seller's identity comes from
/// the JWT and the delivery must already be in DispatchConfirmed.
/// </summary>
public record ConfirmDispatchRequest();

/// <summary>
/// Request DTO for verifying the rider-announced delivery code WITHOUT completing the
/// delivery (two-step flow): on success the delivery moves to DeliveryConfirmed and the
/// buyer is then shown the "Package Received" button.
/// </summary>
public record VerifyDeliveryCodeRequest(string Code);

public record VerifyDispatchCodeRequest(string Code);

public record SubmitInspectionPhotosRequest(
    string? BeforeOpeningPhotoUrl,
    string? AfterOpeningPhotoUrl,
    bool Agreed = true);

/// <summary>
/// Request DTO for submitting a return dispatch. Carries the same anti-phishing
/// <c>WarningDisplayed</c> flag as <see cref="SubmitDispatchRequest"/> for the same reason:
/// the buyer is shown a warning before a return is dispatched, and §5.4 requires that the
/// fact it was shown is logged.
/// </summary>
public record SubmitReturnDispatchRequest(
    string RiderOrBusName,
    string RiderOrBusPhone,
    string? PickupStationName,
    string HandoffPhotoUrl,
    DateTime HandoffPhotoTakenAt,
    bool WarningDisplayed = false);

public record ConfirmReturnPinRequest(string Pin);

/// <summary>
/// Request DTO for logging that the anti-phishing warning was displayed on a PIN verification screen.
/// <c>WarningType</c> indicates which screen: "dispatch" (seller dispatch code screen) or "delivery" (buyer delivery code screen).
/// </summary>
public record LogWarningDisplayedRequest(
    string WarningType);

/// <summary>
/// Request DTO for the mock DTMF entry endpoint.
/// Used during development/testing to simulate a rider entering digits on their phone.
/// </summary>
public record MockDtmfEntryRequest(
    string CallSid,
    string DtmfDigits,
    bool IsDispatchLeg = true);
