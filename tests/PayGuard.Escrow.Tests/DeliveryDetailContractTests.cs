using System.Reflection;
using System.Text.Json;
using PayGuard.Escrow.Application;

namespace PayGuard.Escrow.Tests;

/// <summary>
/// Contract tests for the client-facing delivery DTO.
///
/// Regression guard for the finding that the SHA-256 hash of the full 12-digit
/// IVR split code was being serialized to every client (mobile, web and admin)
/// on every delivery fetch, even though no client ever reads it. The hash is
/// evidence-grade material under
/// `docs/System_Specs/Implemented/Dispatch Architecture.txt` §2 ("store hashed,
/// never plaintext") and §8 (recordings/retainage for dispute review), so it must
/// stay server-side.
///
/// If this test fails, the hash is on the wire again — treat it as a P0.
/// </summary>
public class DeliveryDetailContractTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static DeliveryRecordDetailResult Sample() => new(
        Id: Guid.NewGuid(),
        TransactionId: Guid.NewGuid(),
        Status: "DispatchPinIssued",
        DispatchType: "InformalRider",
        RiderOrBusName: "Rider",
        RiderOrBusPhone: "08000000000",
        PickupStationName: null,
        PickupStationAddress: null,
        FormalCourierName: null,
        FormalCourierTrackingCode: null,
        HandoffPhotoUrl: "https://cdn.example/handoff.jpg",
        HandoffPhotoTakenAt: DateTime.UtcNow,
        DispatchedAt: DateTime.UtcNow,
        ConfirmedAt: null,
        StillWaitingPingCount: 0,
        LastStillWaitingPing: null,
        PinAttemptCount: 0,
        FlaggedForReview: false,
        FlaggedReviewReason: null,
        CreatedAt: DateTime.UtcNow,
        SellerPin: "123456",
        BuyerPin: "654321",
        DispatchAttemptCount: 0,
        DeliveryAttemptCount: 0,
        DispatchCallSid: "CA-test",
        DeliveryCallSid: null,
        DispatchCallRecordingUrl: null,
        DeliveryCallRecordingUrl: null,
        DispatchConfirmedAt: null,
        LockedReason: null,
        ReissueCount: 0,
        HasReissueAvailable: true);

    [Fact]
    public void DetailResult_ExposesNoHashBearingProperty()
    {
        var offenders = typeof(DeliveryRecordDetailResult)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.Name)
            .Where(n => n.Contains("Hash", StringComparison.OrdinalIgnoreCase)
                        || n.Contains("FullCode", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.True(offenders.Count == 0,
            "DeliveryRecordDetailResult must never project the full-code hash. Offending properties: "
            + string.Join(", ", offenders));
    }

    [Fact]
    public void DetailResult_SerializedPayloadContainsNoHashField()
    {
        var json = JsonSerializer.Serialize(Sample(), JsonOptions);

        Assert.DoesNotContain("fullCodeHash", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("FullCode", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DetailResult_StillProjectsBothHalvesForRoleGatedDisplay()
    {
        // Each client shows only the half for the active leg (sellerPin at
        // DispatchPinIssued, buyerPin at RiderArrived). Removing these outright
        // would break that display, so assert they are still present — the
        // per-party scoping that replaces them is tracked separately.
        var json = JsonSerializer.Serialize(Sample(), JsonOptions);

        Assert.Contains("sellerPin", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("buyerPin", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DetailResult_KeepsLockoutAndAuditSignals()
    {
        // The lockout/overdue surface (finding DD-07) is built on these fields;
        // a refactor must not quietly drop them.
        var names = typeof(DeliveryRecordDetailResult)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var required in new[]
                 {
                     nameof(DeliveryRecordDetailResult.LockedReason),
                     nameof(DeliveryRecordDetailResult.PinAttemptCount),
                     nameof(DeliveryRecordDetailResult.DispatchAttemptCount),
                     nameof(DeliveryRecordDetailResult.DeliveryAttemptCount),
                     nameof(DeliveryRecordDetailResult.ReissueCount),
                     nameof(DeliveryRecordDetailResult.HasReissueAvailable),
                     nameof(DeliveryRecordDetailResult.FlaggedForReview),
                     nameof(DeliveryRecordDetailResult.FlaggedReviewReason),
                     nameof(DeliveryRecordDetailResult.StillWaitingPingCount),
                     nameof(DeliveryRecordDetailResult.LastStillWaitingPing)
                 })
        {
            Assert.Contains(required, names);
        }
    }
}
