namespace PayGuard.Shared.Enums;

/// <summary>
/// Standing tier labels (Axis 2). Computed from standing_score with hysteresis.
/// POOR=0-29, FAIR=30-54, GOOD=55-74, STRONG=75-89, EXCELLENT=90-100.
/// </summary>
public enum StandingTier
{
    Poor = 0,
    Fair = 1,
    Good = 2,
    Strong = 3,
    Excellent = 4
}

/// <summary>
/// Experience level (Axis 1). Based on lifetime completed transactions only.
/// NEW=&lt;5, DEVELOPING=5-49, EXPERIENCED=50-499, VETERAN=500+.
/// This value is monotonic — never decreases.
/// </summary>
public enum ExperienceLevel
{
    New = 0,
    Developing = 1,
    Experienced = 2,
    Veteran = 3
}

/// <summary>
/// Directional trend indicator for the user-facting display layer.
/// </summary>
public enum TrustTrend
{
    Declining = -1,
    Stable = 0,
    Improving = 1
}

/// <summary>
/// Event types recorded in the trust_score_event_ledger (append-only).
/// </summary>
public enum TrustScoreEventType
{
    TransactionCompleted,
    DisputeOpened,
    DisputeResolvedForUser,
    DisputeResolvedAgainstUser,
    DisputeResolvedIndeterminate,
    KycVerified,
    KycRevoked,
    WindowRolloff,
    ManualAdminAdjustment,
    AppealGranted,
    TierDropCapApplied
}

/// <summary>
/// Severity classification for a resolved dispute. Required by the scoring engine
/// to compute the correct penalty weight. Must be captured at dispute close time.
/// </summary>
public enum DisputeSeverity
{
    /// <summary>Delivery delayed, communication issues, packaging concerns. Lowest penalty.</summary>
    MinorQualityComplaint = 0,
    /// <summary>Item doesn't match description/photos. Standard penalty.</summary>
    ItemNotAsDescribed = 1,
    /// <summary>Item was never delivered. High penalty.</summary>
    NonDeliveryConfirmed = 2,
    /// <summary>Proven fraudulent activity. Full penalty — bypasses all caps and dampening.</summary>
    ConfirmedFraud = 3
}

/// <summary>
/// Status of a score appeal. Open → UnderReview → Granted or Denied.
/// </summary>
public enum ScoreAppealStatus
{
    Open = 0,
    UnderReview = 1,
    Granted = 2,
    Denied = 3
}

// FaultParty is defined in EscrowEnums.cs (SellerFault, BuyerFault, Indeterminate)
