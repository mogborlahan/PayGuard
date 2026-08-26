using PayGuard.Escrow.Domain;
using PayGuard.Shared.Enums;

namespace PayGuard.Escrow.Tests;

/// <summary>
/// Covers the "Rider is Here" (rider-arrival) flow on the delivery record:
/// the buyer acknowledges arrival, an outbound call announces the buyer's
/// delivery code to the rider, the delivery moves to RiderArrived, and the
/// buyer's in-app code confirmation unlocks.
/// </summary>
public class DeliveryRecordRiderArrivalTests
{
    private static DeliveryRecord InTransitRecord()
    {
        var record = new DeliveryRecord(Guid.NewGuid(), transactionAmount: 50_000m);
        record.SubmitDispatch(
            DispatchType.InformalRider,
            "Bike Rider",
            "08012345678",
            pickupStationName: null,
            pickupStationAddress: null,
            formalCourierName: null,
            formalCourierTrackingCode: null,
            deliveryPin: "123456",
            handoffPhotoUrl: "https://cdn.payguard.com/handoff-1.jpg",
            handoffPhotoTakenAt: DateTime.UtcNow,
            informalAcknowledged: true);
        record.SetIvrCodes(
            fullCodeHash: "abc123hash",
            sellerPin: "123456",
            buyerPin: "789012");
        record.RecordDispatchCallInitiated("call-dispatch-1");
        record.TryVerifyDispatchDtmf("123456"); // → DispatchConfirmed
        record.MarkInTransit();                 // → InTransit
        return record;
    }

    [Fact]
    public void RecordRiderArrival_WhenInTransit_MovesToRiderArrived()
    {
        var record = InTransitRecord();

        record.RecordRiderArrival("call-arrival-1");

        Assert.Equal(DeliveryStatus.RiderArrived, record.Status);
        Assert.Equal("call-arrival-1", record.DeliveryCallSid);
    }

    [Fact]
    public void RecordRiderArrival_WhenNotInTransit_Throws()
    {
        var record = new DeliveryRecord(Guid.NewGuid(), transactionAmount: 10_000m); // AwaitingDispatch

        var ex = Assert.Throws<InvalidOperationException>(() => record.RecordRiderArrival("call-x"));
        Assert.Contains("rider arrival", ex.Message);
    }

    [Fact]
    public void CanConfirmDeliveryNow_IsTrueAfterRiderArrival()
    {
        var record = InTransitRecord();
        Assert.False(record.CanConfirmDeliveryNow); // in transit — rider not yet arrived

        record.RecordRiderArrival("call-arrival-2");

        Assert.True(record.CanConfirmDeliveryNow);
    }

    [Fact]
    public void TryConfirmDelivery_AcceptsRiderAnnouncedBuyerCode()
    {
        var record = InTransitRecord();
        record.RecordRiderArrival("call-arrival-3");

        // The 6-digit buyer code announced to the rider in the arrival call is
        // what the rider reads to the buyer in person — it must confirm delivery.
        var ok = record.TryConfirmDelivery("789012");

        Assert.True(ok);
        Assert.Equal(DeliveryStatus.DeliveryConfirmed, record.Status);
        Assert.NotNull(record.ConfirmedAt);
    }

    [Fact]
    public void TryConfirmDelivery_StillAcceptsLegacySixDigitPin()
    {
        var record = InTransitRecord();
        record.RecordRiderArrival("call-arrival-4");

        // Legacy 6-digit delivery PIN keeps working through the same endpoint.
        var ok = record.TryConfirmDelivery("123456");

        Assert.True(ok);
        Assert.Equal(DeliveryStatus.DeliveryConfirmed, record.Status);
    }

    [Fact]
    public void TryConfirmDelivery_WithWrongCode_CountsAttemptAndDoesNotConfirm()
    {
        var record = InTransitRecord();
        record.RecordRiderArrival("call-arrival-5");

        var ok = record.TryConfirmDelivery("000000");

        Assert.False(ok);
        Assert.NotEqual(DeliveryStatus.DeliveryConfirmed, record.Status);
        Assert.Equal(1, record.PinAttemptCount);
    }
}
