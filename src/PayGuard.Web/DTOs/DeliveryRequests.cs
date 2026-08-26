namespace PayGuard.Web.DTOs;

public record SubmitDispatchRequest(
    string DispatchType,
    string RiderOrBusName,
    string RiderOrBusPhone,
    string? PickupStationName,
    string? PickupStationAddress,
    string? FormalCourierName,
    string? FormalCourierTrackingCode,
    string? HandoffPhotoUrl,
    DateTime? HandoffPhotoTakenAt,
    bool InformalAcknowledged = false);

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

public record SubmitReturnDispatchRequest(
    string RiderOrBusName,
    string RiderOrBusPhone,
    string? PickupStationName,
    string HandoffPhotoUrl,
    DateTime HandoffPhotoTakenAt);

public record ConfirmReturnPinRequest(string Pin);

/// <summary>
/// Request DTO for the mock DTMF entry endpoint.
/// Used during development/testing to simulate a rider entering digits on their phone.
/// </summary>
public record MockDtmfEntryRequest(
    string CallSid,
    string DtmfDigits,
    bool IsDispatchLeg = true);
