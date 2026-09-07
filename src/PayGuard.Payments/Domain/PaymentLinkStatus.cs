namespace PayGuard.Payments.Domain;

public enum PaymentLinkStatus
{
    Active = 0,
    Used = 1,
    Expired = 2,
    Cancelled = 3,

    /// <summary>
    /// Revoked by the creator's credential rotation (EscrowID_Hardening spec §7.2,
    /// §30) — a link minted under a stale authorization version that can no longer
    /// be redeemed. Distinct from Cancel (creator/decline) and Expired (timeout).
    /// </summary>
    Revoked = 4
}

/// <summary>
/// Explicit classification of an escrow link's redemption semantics
/// (EscrowID_Hardening spec §5.3). The classification must never be implicit.
/// </summary>
public enum EscrowLinkType
{
    /// <summary>
    /// Created for a known intended buyer (LockedBuyerId set at creation). Redemption
    /// requires the authenticated user's identity to match the intended buyer.
    /// This is the default and preferred mode.
    /// </summary>
    Directed = 0,

    /// <summary>
    /// Created without a specific recipient — whoever redeems it first becomes the
    /// buyer. Redemption is an atomic first-valid-claim: exactly one user may
    /// transition the link from Active to Used. Subject to stricter controls
    /// (shorter default expiry, rate limiting on redemption attempts).
    /// </summary>
    Open = 1
}
