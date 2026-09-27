using PayGuard.Escrow.Domain;
using PayGuard.Shared.Enums;

namespace PayGuard.Escrow.Tests;

/// <summary>
/// Covers the persistence of the anti-phishing warning disclosure on both the
/// outbound and the return leg.
///
/// `docs/System_Specs/Implemented/Dispatch Architecture.txt` §5.4 requires the
/// anti-phishing warning to be shown to both the seller and the buyer, and
/// requires the fact it was shown to be "logged with a timestamp for audit
/// purposes". Before this, the warning was shown by the clients and logged
/// nowhere, so the requirement was satisfied visually and violated on paper.
///
/// The flag is deliberately optional rather than enforced server-side. That
/// looks weak, and it is, but the alternative is worse: a hard requirement makes
/// the field a checkbox a client can send without displaying anything, which
/// turns the audit trail into a self-attestation. Leaving it optional means the
/// column records "the client did not claim the warning was shown", which is
/// true and is worth knowing. `WarningDisplayedAt` is the load-bearing half.
/// </summary>
public class DispatchWarningAuditFieldTests
{
    private static DeliveryRecord Submitted(
        bool warningDisplayed,
        bool informalAcknowledged = false)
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
            informalAcknowledged: informalAcknowledged,
            warningDisplayed: warningDisplayed);
        return record;
    }

    [Fact]
    public void SubmitDispatch_ClaimingTheWarning_StampsTheTimestamp()
    {
        var before = DateTime.UtcNow;
        var record = Submitted(warningDisplayed: true);
        var after = DateTime.UtcNow;

        Assert.True(record.WarningDisplayed);
        Assert.NotNull(record.WarningDisplayedAt);
        // Assert the stamp is real rather than merely present: a DateTime.MinValue
        // sentinel would satisfy a null-check while proving nothing.
        Assert.InRange(record.WarningDisplayedAt!.Value, before, after);
    }

    [Fact]
    public void SubmitDispatch_NotClaimingTheWarning_LeavesBothFieldsEmpty()
    {
        var record = Submitted(warningDisplayed: false);

        Assert.False(record.WarningDisplayed);
        Assert.Null(record.WarningDisplayedAt);
    }

    [Fact]
    public void SubmitDispatch_DefaultsToNotDisplayed()
    {
        // An older client that never learned about the field must still compile and
        // still work. It must also not get a free pass: it claims nothing, so nothing
        // is recorded.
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
            handoffPhotoTakenAt: DateTime.UtcNow);

        Assert.False(record.WarningDisplayed);
        Assert.Null(record.WarningDisplayedAt);
    }

    [Fact]
    public void SubmitDispatch_StampsBothDisclosuresIndependently()
    {
        // The two disclosures are separate promises: §5.4's phishing warning applies to
        // every dispatch type, while step 1.5's acknowledgment applies to informal
        // dispatch only. Coupling them would force a formal-courier seller to
        // acknowledge a disclosure they were never shown.
        var record = Submitted(warningDisplayed: true, informalAcknowledged: true);

        Assert.True(record.WarningDisplayed);
        Assert.NotNull(record.WarningDisplayedAt);
        Assert.True(record.InformalAcknowledged);
        Assert.NotNull(record.InformalAcknowledgedAt);
    }

    [Fact]
    public void SubmitReturnDispatch_ClaimingTheWarning_StampsTheTimestamp()
    {
        var record = new ReturnRecord(
            Guid.NewGuid(),
            Guid.NewGuid(),
            FaultParty.BuyerRemorse,
            CostResponsibility.Split,
            DateTime.UtcNow.AddDays(7));

        var before = DateTime.UtcNow;
        record.SubmitReturnDispatch(
            "Return Rider",
            "08012345678",
            pickupStationName: null,
            returnPin: "123456",
            handoffPhotoUrl: "https://cdn.payguard.com/return-1.jpg",
            handoffPhotoTakenAt: DateTime.UtcNow,
            warningDisplayed: true);
        var after = DateTime.UtcNow;

        Assert.True(record.WarningDisplayed);
        Assert.NotNull(record.WarningDisplayedAt);
        Assert.InRange(record.WarningDisplayedAt!.Value, before, after);
    }

    [Fact]
    public void SubmitReturnDispatch_NotClaimingTheWarning_LeavesBothFieldsEmpty()
    {
        var record = new ReturnRecord(
            Guid.NewGuid(),
            Guid.NewGuid(),
            FaultParty.BuyerRemorse,
            CostResponsibility.Split,
            DateTime.UtcNow.AddDays(7));

        record.SubmitReturnDispatch(
            "Return Rider",
            "08012345678",
            pickupStationName: null,
            returnPin: "123456",
            handoffPhotoUrl: "https://cdn.payguard.com/return-1.jpg",
            handoffPhotoTakenAt: DateTime.UtcNow);

        Assert.False(record.WarningDisplayed);
        Assert.Null(record.WarningDisplayedAt);
    }

    [Fact]
    public void SubmitReturnDispatch_StillRequiresTheHandoffPhoto()
    {
        // The warning flag must not have been introduced as a way to satisfy the
        // photo requirement. A return with no photo is still rejected, warning or
        // not — the photo is the physical evidence, the warning is a disclosure.
        var record = new ReturnRecord(
            Guid.NewGuid(),
            Guid.NewGuid(),
            FaultParty.BuyerRemorse,
            CostResponsibility.Split,
            DateTime.UtcNow.AddDays(7));

        Assert.Throws<ArgumentException>(() => record.SubmitReturnDispatch(
            "Return Rider",
            "08012345678",
            pickupStationName: null,
            returnPin: "123456",
            handoffPhotoUrl: "",
            handoffPhotoTakenAt: DateTime.UtcNow,
            warningDisplayed: true));
    }
}
