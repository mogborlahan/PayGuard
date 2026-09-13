using PayGuard.Shared.Abstractions;

namespace PayGuard.Escrow.Domain;

/// <summary>
/// Records every attempt to access/redeem a payment link at /pay/{token} (§4, §7)
/// and every failed redemption attempt (spec §28 — failed redemption attempts must
/// be audited). Used for fraud detection, brute-force lockout on OPEN links (§6.3),
/// and audit trails. Append-only — never modified after creation.
/// </summary>
public class LinkAccessAttempt : BaseEntity
{
    /// <summary>The payment link's token hash (not the raw token).</summary>
    public string TokenHash { get; private set; }

    /// <summary>The transaction ID associated with the link, if any.</summary>
    public Guid? TransactionId { get; private set; }

    /// <summary>The account ID that attempted access, if authenticated.</summary>
    public Guid? AttemptedAccountId { get; private set; }

    /// <summary>Result of the access check.</summary>
    public LinkAccessResult Result { get; private set; }

    /// <summary>The IP address of the requester.</summary>
    public string? IpAddress { get; private set; }

    /// <summary>The User-Agent header from the request.</summary>
    public string? UserAgent { get; private set; }

    private LinkAccessAttempt()
    {
        TokenHash = string.Empty;
    }

    public LinkAccessAttempt(
        string tokenHash,
        Guid? transactionId,
        Guid? attemptedAccountId,
        LinkAccessResult result,
        string? ipAddress,
        string? userAgent)
    {
        TokenHash = tokenHash;
        TransactionId = transactionId;
        AttemptedAccountId = attemptedAccountId;
        Result = result;
        IpAddress = ipAddress;
        UserAgent = userAgent;
    }
}

/// <summary>
/// Possible results of a payment link access check.
/// </summary>
public enum LinkAccessResult
{
    /// <summary>Authenticated user matched the locked buyer.</summary>
    Match = 0,

    /// <summary>Authenticated user did NOT match the locked buyer.</summary>
    Mismatch = 1,

    /// <summary>Visitor was not authenticated.</summary>
    Unauthenticated = 2,

    /// <summary>Link has expired.</summary>
    Expired = 3,

    /// <summary>Transaction was already funded (payment already made).</summary>
    AlreadyFunded = 4,

    /// <summary>Transaction was cancelled.</summary>
    Cancelled = 5,

    /// <summary>
    /// A redemption attempt failed (invalid/stale credential, identity mismatch, or
    /// lost concurrent claim). Tracked for brute-force lockout on OPEN links (spec
    /// §6.3, §36).
    /// </summary>
    FailedRedeem = 6,

    /// <summary>
    /// A redemption attempt was rejected by the per-link lockout gate (spec §6.3),
    /// either because the failure threshold was reached or because the counter
    /// could not be read and the gate failed closed (roadmap R-3). Audited for
    /// completeness but deliberately NOT counted toward the lockout threshold
    /// (the counter only sums FailedRedeem), so lockout rejections and telemetry
    /// outages cannot extend the window indefinitely.
    /// </summary>
    RateLimited = 7
}
