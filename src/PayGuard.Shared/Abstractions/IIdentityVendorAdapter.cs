namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Provider-abstraction interface for identity verification vendors.
/// Follows the same pattern as <c>IPaymentProviderAdapter</c> (§6.2).
/// Prembly is the primary implementation; secondary vendors can be added for resilience.
/// </summary>
public interface IIdentityVendorAdapter
{
    /// <summary>Human-readable name of this vendor (e.g., "Prembly", "VerifyMe").</summary>
    string VendorName { get; }

    /// <summary>True if this vendor is currently operational (health check).</summary>
    bool IsHealthy { get; }

    /// <summary>
    /// Verifies a Bank Verification Number (BVN).
    /// Returns the account holder's details for cross-matching against user-provided data.
    /// </summary>
    Task<IdentityVerificationResult> VerifyBvnAsync(string bvn, CancellationToken ct = default);

    /// <summary>
    /// Verifies a National Identification Number (NIN).
    /// Returns the identity holder's details for cross-matching against user-provided data.
    /// </summary>
    Task<IdentityVerificationResult> VerifyNinAsync(string nin, CancellationToken ct = default);

    /// <summary>
    /// Performs a combined NIN verification + face match in a single API call.
    /// More efficient than calling VerifyNinAsync + VerifyFaceMatchAsync separately.
    /// </summary>
    Task<NinWithFaceResult> VerifyNinWithFaceAsync(string nin, string image, string? dateOfBirth = null, CancellationToken ct = default);

    /// <summary>
    /// Performs a combined BVN verification + face match in a single API call.
    /// More efficient than calling VerifyBvnAsync + VerifyFaceMatchAsync separately.
    /// </summary>
    Task<BvnWithFaceResult> VerifyBvnWithFaceAsync(string bvn, string image, CancellationToken ct = default);

    /// <summary>
    /// Performs a liveness face-match check between a user's selfie and their
    /// passport photograph from the verified NIN/BVN record.
    /// </summary>
    Task<FaceMatchResult> VerifyFaceMatchAsync(string selfieImageUrl, string referenceImageUrl, CancellationToken ct = default);

    /// <summary>
    /// Checks if a face image is from a real live person (anti-spoofing/deepfake detection).
    /// </summary>
    Task<LivelinessCheckResult> FaceLivelinessCheckAsync(string image, CancellationToken ct = default);

    /// <summary>
    /// Verifies a bank account number + bank code and returns the account holder name.
    /// </summary>
    Task<BankAccountVerificationResult> VerifyBankAccountAsync(string accountNumber, string bankCode, CancellationToken ct = default);

    /// <summary>
    /// Checks the vendor's API health/availability.
    /// Returns true if the vendor is reachable and responding.
    /// </summary>
    Task<bool> CheckHealthAsync(CancellationToken ct = default);
}

/// <summary>
/// Result of an identity verification (BVN or NIN lookup).
/// Contains the data returned by the vendor for cross-matching.
/// </summary>
public record IdentityVerificationResult(
    bool IsVerified,
    string VerificationReference,
    string? FirstName,
    string? LastName,
    string? DateOfBirth,
    string? PhoneNumber,
    string? PhotoUrl,
    string? AdditionalData,
    string? ErrorMessage);

/// <summary>
/// Result of a face-match verification between a selfie and reference photo.
/// </summary>
public record FaceMatchResult(
    bool IsMatch,
    double ConfidenceScore,
    string VerificationReference,
    string? ErrorMessage);

/// <summary>
/// Result of a combined NIN + face match verification.
/// Contains full NIN profile data plus face match confidence.
/// </summary>
public record NinWithFaceResult(
    bool IsVerified,
    string VerificationReference,
    string? FirstName,
    string? LastName,
    string? DateOfBirth,
    string? PhoneNumber,
    string? Photo,
    string? Signature,
    string? NinNumber,
    double? FaceMatchConfidence,
    string? ErrorMessage);

/// <summary>
/// Result of a combined BVN + face match verification.
/// Contains full BVN profile data plus face match confidence.
/// </summary>
public record BvnWithFaceResult(
    bool IsVerified,
    string VerificationReference,
    string? FirstName,
    string? LastName,
    string? MiddleName,
    string? DateOfBirth,
    string? PhoneNumber,
    string? Email,
    string? BvnNumber,
    string? Gender,
    double? FaceMatchConfidence,
    string? ErrorMessage);

/// <summary>
/// Result of a face liveliness check (anti-spoofing/deepfake detection).
/// </summary>
public record LivelinessCheckResult(
    bool IsAlive,
    double Confidence,
    double ConfidencePercentage,
    string VerificationReference,
    string? ErrorMessage);

/// <summary>
/// Result of a bank account verification (account number + bank code resolution).
/// </summary>
public record BankAccountVerificationResult(
    bool IsVerified,
    string AccountNumber,
    string? AccountName,
    string? BankCode,
    string? VerificationReference,
    string? ErrorMessage)
{
    /// <summary>
    /// True when this result came from a simulated/mock vendor rather than a real
    /// bank-account lookup. Callers should not enforce real-money identity-name
    /// matching against fabricated mock profiles.
    /// </summary>
    public bool IsMock { get; init; }
}
