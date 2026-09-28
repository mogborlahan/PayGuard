using PayGuard.Escrow.Domain;
using PayGuard.Shared.Enums;

namespace PayGuard.Escrow.Tests;

/// <summary>
/// Covers the inbound handoff leg on the delivery record: the buyer's tap arms the leg, an
/// ANI-matched inbound call records the arrival, and only then does the buyer's in-app code
/// confirmation unlock.
/// </summary>
/// <remarks>
/// The two-step shape is the invariant worth defending. Previously a single tap both armed and
/// completed the handoff, so "the buyer tapped" and "a rider is present" were indistinguishable.
/// A buyer could therefore confirm their own delivery alone. <see cref="DeliveryRecord.ArmInboundDeliveryCall"/>
/// and <see cref="DeliveryRecord.RecordRiderArrival"/> are now separate and only the second
/// unlocks <see cref="DeliveryRecord.CanConfirmDeliveryNow"/>.
/// </remarks>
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

    // ── Arming ──────────────────────────────────────────────────────────────────

    [Fact]
    public void ArmInboundDeliveryCall_WhenInTransit_MovesToDeliveryCallInProgress()
    {
        var record = InTransitRecord();

        record.ArmInboundDeliveryCall();

        Assert.Equal(DeliveryStatus.DeliveryCallInProgress, record.Status);
        // No call has been placed, so there is nothing to record. A SID here would let an unbound
        // arrival look bound in the call log.
        Assert.Null(record.DeliveryCallSid);
    }

    [Fact]
    public void ArmInboundDeliveryCall_WhenNotInTransit_Throws()
    {
        var record = new DeliveryRecord(Guid.NewGuid(), transactionAmount: 10_000m); // AwaitingDispatch

        var ex = Assert.Throws<InvalidOperationException>(() => record.ArmInboundDeliveryCall());
        Assert.Contains("AwaitingDispatch", ex.Message);
    }

    [Fact]
    public void ArmInboundDeliveryCall_WhenAlreadyArmed_Throws()
    {
        var record = InTransitRecord();
        record.ArmInboundDeliveryCall();

        Assert.Throws<InvalidOperationException>(() => record.ArmInboundDeliveryCall());
        Assert.Equal(DeliveryStatus.DeliveryCallInProgress, record.Status);
    }

    [Fact]
    public void ArmInboundDeliveryCall_WhenRiderAlreadyArrived_Throws()
    {
        // Must not rewind a completed handoff back to armed — that would re-open the buyer's code
        // entry on a delivery that has already been confirmed.
        var record = InTransitRecord();
        record.ArmInboundDeliveryCall();
        record.RecordRiderArrival("call-arrival-1");

        Assert.Throws<InvalidOperationException>(() => record.ArmInboundDeliveryCall());
        Assert.Equal(DeliveryStatus.RiderArrived, record.Status);
    }

    [Fact]
    public void CanConfirmDeliveryNow_IsFalseWhileMerelyArmed()
    {
        // The possession proof is the whole reason the leg is split. If arming alone unlocked
        // confirmation, the inbound call would be decorative and a buyer could confirm their own
        // delivery with no rider present.
        var record = InTransitRecord();

        record.ArmInboundDeliveryCall();

        Assert.Equal(DeliveryStatus.DeliveryCallInProgress, record.Status);
        Assert.False(record.CanConfirmDeliveryNow);
    }

    // ── Arrival ─────────────────────────────────────────────────────────────────

    [Fact]
    public void RecordRiderArrival_WhenArmed_MovesToRiderArrived()
    {
        var record = InTransitRecord();
        record.ArmInboundDeliveryCall();

        record.RecordRiderArrival("call-inbound-1");

        Assert.Equal(DeliveryStatus.RiderArrived, record.Status);
        Assert.Equal("call-inbound-1", record.DeliveryCallSid);
    }

    [Fact]
    public void RecordRiderArrival_WhenNotArmed_Throws()
    {
        // In transit but never armed: the arrival call is the proof, so it cannot be recorded
        // without the leg having been armed first.
        var record = InTransitRecord();

        var ex = Assert.Throws<InvalidOperationException>(() => record.RecordRiderArrival("call-x"));
        Assert.Contains("rider arrival", ex.Message);
        Assert.Equal(DeliveryStatus.InTransit, record.Status);
    }

    [Fact]
    public void RecordRiderArrival_WhenCalledTwice_Throws()
    {
        // A second inbound call must not re-announce the code: the buyer would hear it twice for
        // one handoff.
        var record = InTransitRecord();
        record.ArmInboundDeliveryCall();
        record.RecordRiderArrival("call-inbound-1");

        Assert.Throws<InvalidOperationException>(() => record.RecordRiderArrival("call-inbound-2"));
        Assert.Equal("call-inbound-1", record.DeliveryCallSid);
    }

    [Fact]
    public void RecordRiderArrival_WithBlankCallSid_Throws()
    {
        var record = InTransitRecord();
        record.ArmInboundDeliveryCall();

        Assert.Throws<InvalidOperationException>(() => record.RecordRiderArrival("   "));
        Assert.Equal(DeliveryStatus.DeliveryCallInProgress, record.Status);
    }

    // ── Buyer confirmation, unlocked only by arrival ───────────────────────────

    [Fact]
    public void CanConfirmDeliveryNow_IsTrueAfterTheInboundCallBinds()
    {
        var record = InTransitRecord();
        Assert.False(record.CanConfirmDeliveryNow);  // in transit
        record.ArmInboundDeliveryCall();
        Assert.False(record.CanConfirmDeliveryNow);  // armed, but no rider proven
        record.RecordRiderArrival("call-inbound-1");

        Assert.True(record.CanConfirmDeliveryNow);
    }

    [Fact]
    public void TryConfirmDelivery_AcceptsCodeAnnouncedOnTheInboundCall()
    {
        var record = InTransitRecord();
        record.ArmInboundDeliveryCall();
        record.RecordRiderArrival("call-inbound-1");

        // The buyer's 6-digit half, announced by the inbound call, which the buyer then types into
        // the app. Both halves of the handoff are required: the call proves the rider is present
        // and speaking from the declared number; the code proves the buyer received the item.
        var ok = record.TryConfirmDelivery("789012");

        Assert.True(ok);
        Assert.Equal(DeliveryStatus.DeliveryConfirmed, record.Status);
        Assert.NotNull(record.ConfirmedAt);
    }

    [Fact]
    public void TryConfirmDelivery_WhileMerelyArmed_IsRefused()
    {
        // The buyer cannot shortcut the call: arming is not proof of a rider. Consistent with the
        // rest of the domain, a wrong *state* throws while a wrong *code* returns false — the
        // former is a programming/order error, the latter is a user mistake worth counting.
        var record = InTransitRecord();
        record.ArmInboundDeliveryCall();

        var ex = Assert.Throws<InvalidOperationException>(() => record.TryConfirmDelivery("789012"));

        Assert.Contains("DeliveryCallInProgress", ex.Message);
        Assert.NotEqual(DeliveryStatus.DeliveryConfirmed, record.Status);
        // A refused attempt must not burn a PIN attempt: the buyer has not typed anything wrong.
        Assert.Equal(0, record.PinAttemptCount);
    }

    [Fact]
    public void TryConfirmDelivery_StillAcceptsLegacySixDigitPin()
    {
        var record = InTransitRecord();
        record.ArmInboundDeliveryCall();
        record.RecordRiderArrival("call-inbound-2");

        // Legacy 6-digit delivery PIN keeps working through the same endpoint.
        var ok = record.TryConfirmDelivery("123456");

        Assert.True(ok);
        Assert.Equal(DeliveryStatus.DeliveryConfirmed, record.Status);
    }

    [Fact]
    public void TryConfirmDelivery_WithWrongCode_CountsAttemptAndDoesNotConfirm()
    {
        var record = InTransitRecord();
        record.ArmInboundDeliveryCall();
        record.RecordRiderArrival("call-inbound-3");

        var ok = record.TryConfirmDelivery("000000");

        Assert.False(ok);
        Assert.NotEqual(DeliveryStatus.DeliveryConfirmed, record.Status);
        Assert.Equal(1, record.PinAttemptCount);
    }
}
