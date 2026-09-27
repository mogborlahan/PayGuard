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
        HasReissueAvailable: true,
        WarningDisplayed: true,
        WarningDisplayedAt: DateTime.UtcNow,
        InformalAcknowledged: true,
        InformalAcknowledgedAt: DateTime.UtcNow,
        LatestDispatchCallOutcome: "NoAnswer",
        LatestDispatchCallAt: DateTime.UtcNow);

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

    [Fact]
    public void DetailResult_ProjectsThePhishingWarningAuditFields()
    {
        // "Dispatch Architecture.txt" §5.4 requires the anti-phishing warning to be shown
        // to both parties and requires the fact it was shown to be logged with a timestamp
        // "for audit purposes". The timestamp is the evidence; the boolean without it is
        // just a claim. Both must be readable, or the compliance claim is unverifiable
        // and the audit trail is write-only.
        var names = typeof(DeliveryRecordDetailResult)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains(nameof(DeliveryRecordDetailResult.WarningDisplayed), names);
        Assert.Contains(nameof(DeliveryRecordDetailResult.WarningDisplayedAt), names);
    }

    [Fact]
    public void DetailResult_ProjectsTheInformalAcknowledgementAuditFields()
    {
        // "delivery_and_return_flow.txt" step 1.5 requires the informal-dispatch
        // disclosure to be logged as "Boolean + Timestamp". Both were persisted but
        // neither was readable through the API.
        var names = typeof(DeliveryRecordDetailResult)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains(nameof(DeliveryRecordDetailResult.InformalAcknowledged), names);
        Assert.Contains(nameof(DeliveryRecordDetailResult.InformalAcknowledgedAt), names);
    }

    [Fact]
    public void DetailResult_ProjectsTheLatestDispatchCallOutcome()
    {
        // §5.8/DD-T12 need the outcome of the last outbound call to render specific copy
        // ("didn't answer" vs "wrong code" vs "call dropped"). A generic status string
        // cannot distinguish those, which is why this field exists.
        var json = JsonSerializer.Serialize(Sample(), JsonOptions);

        Assert.Contains("latestDispatchCallOutcome", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("NoAnswer", json, StringComparison.Ordinal);
    }

    [Fact]
    public void LatestDispatchCallOutcome_IsAStringNotAnEnum()
    {
        // A deliberate constraint, not an accident. IvrCallLog is the append-only table
        // that already records the spec's five outcomes (Match/Mismatch/NoAnswer/Dropped/
        // Timeout) per call. Projecting that same fact as a strongly-typed enum on the DTO
        // would suggest the value is a validated, closed set owned by the DTO; it is not —
        // it is whatever the call log says, and the call log is the evidence a dispute
        // would be argued from. Null ("no dispatch call has completed yet") is a real and
        // distinct state that a non-nullable enum cannot express. Asserting the shape here
        // documents the decision so a later reader does not "improve" it into an enum.
        var prop = typeof(DeliveryRecordDetailResult)
            .GetProperty(nameof(DeliveryRecordDetailResult.LatestDispatchCallOutcome));

        Assert.NotNull(prop);
        Assert.Equal(typeof(string), prop!.PropertyType);
    }

    [Fact]
    public void DetailResult_NullDispatchOutcomeSurvivesSerialization()
    {
        // The state a seller is in while the outbound call is still ringing must reach the
        // client as null, not as a missing key the UI has to guess about, and not coerced
        // to some "pending" sentinel that is not in the spec's taxonomy.
        var sample = Sample() with
        {
            LatestDispatchCallOutcome = null,
            LatestDispatchCallAt = null
        };

        var json = JsonSerializer.Serialize(sample, JsonOptions);

        Assert.Contains("latestDispatchCallOutcome", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("null", json, StringComparison.Ordinal);
    }
}
