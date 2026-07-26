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
