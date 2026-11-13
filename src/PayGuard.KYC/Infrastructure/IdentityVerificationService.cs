using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.Infrastructure;

namespace PayGuard.KYC.Infrastructure;

/// <summary>
/// Orchestrates identity verification during user onboarding.
/// Implements fail-closed behavior (§2): if the active identity vendor is
/// unreachable, new registrations pause rather than silently bypassing verification.
///
/// Now uses <see cref="IAdapterSelector{IIdentityVendorAdapter}"/> for runtime-switchable
/// vendor selection — reads from SystemConfiguration table, supports automatic failover
/// between Prembly (primary), Appruve/VerifyMe (backup), and MockIdentityAdapter (dev/test).
///
/// Also enforces name cross-matching between BVN/NIN records and user-provided data,
/// and rate-limits verification attempts per user per time window.
/// </summary>
public class IdentityVerificationService
{
    private readonly IAdapterSelector<IIdentityVendorAdapter> _adapterSelector;
    private readonly ILogger<IdentityVerificationService> _logger;
    private readonly IVerificationQueue _verificationQueue;
    private readonly NinHashingService _ninHashing;

    // Rate limiting: max attempts per user per 24h
    private static readonly TimeSpan RateLimitWindow = TimeSpan.FromHours(24);
    private const int MaxVerificationAttemptsPerWindow = 5;

    public IdentityVerificationService(
        IAdapterSelector<IIdentityVendorAdapter> adapterSelector,
        ILogger<IdentityVerificationService> logger,
        IVerificationQueue verificationQueue,
        NinHashingService ninHashing)
    {
        _adapterSelector = adapterSelector;
        _logger = logger;
        _verificationQueue = verificationQueue;
        _ninHashing = ninHashing;
    }

    /// <summary>
    /// Verifies a user's identity using BVN or NIN. Performs cross-match
    /// against the user's provided name. Fail-closed: if the vendor is
    /// unreachable, returns failure — never skips verification.
    /// </summary>
    public async Task<Result<VerifiedIdentityResult>> VerifyIdentityAsync(
        Guid userId,
        string? bvn,
        string? nin,
        string? selfieUrl,
        string userFirstName,
        string userLastName,
        CancellationToken ct = default)
    {
        // 1. Rate limit check
        if (!await CheckRateLimitAsync(userId, ct))
        {
            return Result.Failure<VerifiedIdentityResult>(
                "Too many verification attempts. Please try again later.");
        }

        // 2. Get the active vendor from config-driven adapter selector
        //    The selector handles routing mode (single/manual/auto/user-choice),
        //    provider health checks, and priority-based failover automatically
        var activeVendor = _adapterSelector.GetActiveAdapter();

        // 3. Vendor health check — fail-closed (§2)   
        if (!activeVendor.IsHealthy && !await activeVendor.CheckHealthAsync(ct))
        {
            // Try fallback to next available vendor
            var allVendors = _adapterSelector.GetAllAdapters();
            var healthyVendor = allVendors.FirstOrDefault(v => v.IsHealthy);
            if (healthyVendor is null)
            {
                foreach (var v in allVendors)
                {
                    if (await v.CheckHealthAsync(ct)) { healthyVendor = v; break; }
                }
            }
            
            if (healthyVendor is null)
            {
                // Queue the registration for retry when vendor recovers. Only the
                // HMAC is queued; the raw NIN must never enter the Redis cache.
                string? ninHash = null;
                if (!string.IsNullOrWhiteSpace(nin))
                {
                    if (!_ninHashing.IsConfigured)
                    {
                        _logger.LogError(
                            "NIN verification queue skipped for user {UserId}: {ConfigKey} is not configured",
                            userId, NinHashingService.ConfigKey);
                        return Result.Failure<VerifiedIdentityResult>(
                            "Identity verification service is temporarily unavailable.");
                    }

                    ninHash = _ninHashing.Hash(nin);
                }

                await _verificationQueue.EnqueueAsync(new PendingVerification(
                    userId, bvn, ninHash, selfieUrl, userFirstName, userLastName, DateTime.UtcNow));

                _logger.LogWarning(
                    "No healthy identity vendor available. Verification queued for user {UserId}. " +
                    "Registration fail-closed — no silent bypass.",
                    userId);

                return Result.Failure<VerifiedIdentityResult>(
                    "Identity verification service is temporarily unavailable. " +
                    "Your registration has been queued and will be processed once the service is restored. " +
                    "You will be notified when verification completes.");
            }
            
            activeVendor = healthyVendor;
        }

        // 4. Attempt verification with the selected identifier
        IdentityVerificationResult? verificationResult = null;
        string verifiedType = string.Empty;

        if (!string.IsNullOrWhiteSpace(bvn))
        {
            var bvnResult = await activeVendor.VerifyBvnAsync(bvn, ct);
            if (bvnResult.IsVerified)
            {
                verificationResult = bvnResult;
                verifiedType = "BVN";
            }
            else
            {
                // Try fallback vendor
                var fallback = GetFallbackVendor(activeVendor);
                if (fallback is not null)
                {
                    var fallbackResult = await fallback.VerifyBvnAsync(bvn, ct);
                    if (fallbackResult.IsVerified)
                    {
                        verificationResult = fallbackResult;
                        verifiedType = "BVN";
                    }
                }
            }
        }
        else if (!string.IsNullOrWhiteSpace(nin))
        {
            var ninResult = await activeVendor.VerifyNinAsync(nin, ct);
            if (ninResult.IsVerified)
            {
                verificationResult = ninResult;
                verifiedType = "NIN";
            }
            else
            {
                var fallback = GetFallbackVendor(activeVendor);
                if (fallback is not null)
                {
                    var fallbackResult = await fallback.VerifyNinAsync(nin, ct);
                    if (fallbackResult.IsVerified)
                    {
                        verificationResult = fallbackResult;
                        verifiedType = "NIN";
                    }
                }
            }
        }
        else
        {
            return Result.Failure<VerifiedIdentityResult>(
                "Either BVN or NIN is required for identity verification.");
        }

        if (verificationResult is null || !verificationResult.IsVerified)
        {
            return Result.Failure<VerifiedIdentityResult>(
                $"{verifiedType} verification failed. Please check your details and try again.");
        }

        // 5. Cross-match names (§2) — compare vendor data with user-provided data
        var crossMatch = CrossMatchNames(
            verificationResult.FirstName,
            verificationResult.LastName,
            userFirstName,
            userLastName);

        // 6. Face-match (if selfie provided and vendor has a reference photo)
        FaceMatchResult? faceMatch = null;
        if (!string.IsNullOrWhiteSpace(selfieUrl) && !string.IsNullOrWhiteSpace(verificationResult.PhotoUrl))
        {
            faceMatch = await activeVendor.VerifyFaceMatchAsync(selfieUrl, verificationResult.PhotoUrl, ct);

            if (faceMatch is null || !faceMatch.IsMatch)
            {
                var fallback = GetFallbackVendor(activeVendor);
                if (fallback is not null)
                {
                    faceMatch = await fallback.VerifyFaceMatchAsync(selfieUrl, verificationResult.PhotoUrl, ct);
                }
            }
        }

        // 6. Record the verification attempt for rate limiting
        await RecordVerificationAttemptAsync(userId, ct);

        _logger.LogInformation(
            "Identity verified for user {UserId}: type={VerifiedType}, reference={Ref}, " +
            "crossMatch={CrossMatch}, faceMatch={FaceMatch}",
            userId, verifiedType, verificationResult.VerificationReference,
            crossMatch.IsMatch, faceMatch?.IsMatch);

        return Result.Success(new VerifiedIdentityResult(
            VerifiedType: verifiedType,
            VerificationReference: verificationResult.VerificationReference,
            FirstName: verificationResult.FirstName,
            LastName: verificationResult.LastName,
            DateOfBirth: verificationResult.DateOfBirth,
            NameCrossMatch: crossMatch,
            FaceMatch: faceMatch,
            AdditionalData: verificationResult.AdditionalData));
    }

    /// <summary>
    /// Cross-matches the vendor-returned name against the user-provided name.
    /// Uses normalized comparison: trim, uppercase, check for containment.
    /// Threshold for what counts as a "match" is configurable per §13.3 (open question).
    /// </summary>
    private static NameCrossMatchResult CrossMatchNames(
        string? vendorFirstName,
        string? vendorLastName,
        string userFirstName,
        string userLastName)
    {
        if (string.IsNullOrWhiteSpace(vendorFirstName) || string.IsNullOrWhiteSpace(vendorLastName))
        {
            return new NameCrossMatchResult(
                IsMatch: false,
                VendorFirstName: vendorFirstName,
                VendorLastName: vendorLastName,
                UserFirstName: userFirstName,
                UserLastName: userLastName,
                Similarity: 0,
                Notes: "Vendor returned incomplete name data");
        }

        var vfn = vendorFirstName.Trim().ToUpperInvariant();
        var vln = vendorLastName.Trim().ToUpperInvariant();
        var ufn = userFirstName.Trim().ToUpperInvariant();
        var uln = userLastName.Trim().ToUpperInvariant();

        // Simple containment-based matching
        var firstNameMatch = vfn.Contains(ufn) || ufn.Contains(vfn);
        var lastNameMatch = vln.Contains(uln) || uln.Contains(vln);

        // Jaccard similarity for names
        var firstNameSim = JaccardSimilarity(vfn, ufn);
        var lastNameSim = JaccardSimilarity(vln, uln);
        var overallSim = (firstNameSim + lastNameSim) / 2.0;

        var match = firstNameMatch && lastNameMatch;
        var notes = match
            ? null
            : $"Name mismatch: vendor='{vendorFirstName} {vendorLastName}', user='{userFirstName} {userLastName}' (sim={overallSim:P0})";

        return new NameCrossMatchResult(
            IsMatch: match,
            VendorFirstName: vendorFirstName,
            VendorLastName: vendorLastName,
            UserFirstName: userFirstName,
            UserLastName: userLastName,
            Similarity: Math.Round(overallSim, 4),
            Notes: notes);
    }

    /// <summary>
    /// Simple Jaccard similarity for character bi-grams in names.
    /// </summary>
    private static double JaccardSimilarity(string a, string b)
    {
        if (string.IsNullOrEmpty(a) && string.IsNullOrEmpty(b)) return 1.0;
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return 0.0;

        var bigramsA = GetBigrams(a);
        var bigramsB = GetBigrams(b);

        var intersection = bigramsA.Intersect(bigramsB).Count();
        var union = bigramsA.Union(bigramsB).Count();

        return union == 0 ? 1.0 : (double)intersection / union;
    }

    private static HashSet<string> GetBigrams(string s)
    {
        var bigrams = new HashSet<string>();
        for (int i = 0; i < s.Length - 1; i++)
            bigrams.Add(s.Substring(i, 2));
        return bigrams;
    }

    /// <summary>
    /// Gets a fallback vendor when the active vendor fails an operation.
    /// Iterates through all registered vendors and returns the first one
    /// that is not the currently active vendor.
    /// </summary>
    private IIdentityVendorAdapter? GetFallbackVendor(IIdentityVendorAdapter activeVendor)
    {
        return _adapterSelector.GetAllAdapters()
            .FirstOrDefault(v => v.VendorName != activeVendor.VendorName);
    }

    private async Task<bool> CheckRateLimitAsync(Guid userId, CancellationToken ct)
    {
        // Rate limiting is tracked via the queue service (Redis-backed)
        return await _verificationQueue.CanAttemptAsync(userId, MaxVerificationAttemptsPerWindow, RateLimitWindow, ct);
    }

    private async Task RecordVerificationAttemptAsync(Guid userId, CancellationToken ct)
    {
        await _verificationQueue.RecordAttemptAsync(userId, RateLimitWindow, ct);
    }
}

/// <summary>
/// Result of a complete identity verification including cross-matching.
/// </summary>
public record VerifiedIdentityResult(
    string VerifiedType,
    string VerificationReference,
    string? FirstName,
    string? LastName,
    string? DateOfBirth,
    NameCrossMatchResult NameCrossMatch,
    FaceMatchResult? FaceMatch,
    string? AdditionalData);

/// <summary>
/// Result of cross-matching vendor-returned name against user-provided name.
/// </summary>
public record NameCrossMatchResult(
    bool IsMatch,
    string? VendorFirstName,
    string? VendorLastName,
    string UserFirstName,
    string UserLastName,
    double Similarity,
    string? Notes);

/// <summary>
/// A pending verification queued because the vendor was unavailable.
/// Stored in Redis for retry when vendor recovers.
/// </summary>
public record PendingVerification(
    Guid UserId,
    string? Bvn,
    string? NinHash,
    string? SelfieUrl,
    string UserFirstName,
    string UserLastName,
    DateTime QueuedAt);

/// <summary>
/// Queue for pending verifications (fail-closed retry queue).
/// </summary>
public interface IVerificationQueue
{
    Task EnqueueAsync(PendingVerification verification, CancellationToken ct = default);
    Task<bool> CanAttemptAsync(Guid userId, int maxAttempts, TimeSpan window, CancellationToken ct = default);
    Task RecordAttemptAsync(Guid userId, TimeSpan window, CancellationToken ct = default);
}
