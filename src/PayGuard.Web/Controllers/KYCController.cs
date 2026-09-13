using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayGuard.Identity.Domain;
using PayGuard.KYC.Application;
using PayGuard.KYC.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.DTOs;
using PayGuard.Shared.Consent;
using PayGuard.Shared.Infrastructure;
using PayGuard.Web.DTOs;
using PayGuard.Admin.Infrastructure;
using PayGuard.Admin.Domain;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Manages KYC (Know Your Customer) document submission, status tracking,
/// identity verification (NIN, BVN, face match), bank account setup,
/// and admin review workflows.
/// </summary>
[ApiController]
[Route("api/kyc")]
[Authorize]
[EnableRateLimiting("Global")]
public class KYCController : BaseController
{
    private readonly KYCService _kycService;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IIdentityVendorAdapter _identityVendor;
    private readonly PiiEncryptionService _piiEncryption;
    private readonly PayGuard.Payments.Infrastructure.PaymentLinkService _paymentLinkService;
    private readonly AdminRepository _adminAudit;
    private readonly ILogger<KYCController> _logger;

    public KYCController(
        KYCService kycService,
        UserManager<ApplicationUser> userManager,
        IIdentityVendorAdapter identityVendor,
        PiiEncryptionService piiEncryption,
        PayGuard.Payments.Infrastructure.PaymentLinkService paymentLinkService,
        AdminRepository adminAudit,
        ILogger<KYCController> logger)
    {
        _kycService = kycService;
        _userManager = userManager;
        _identityVendor = identityVendor;
        _piiEncryption = piiEncryption;
        _paymentLinkService = paymentLinkService;
        _adminAudit = adminAudit;
        _logger = logger;
    }

    [HttpPost("documents")]
    [ProducesResponseType(typeof(KycDocumentResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SubmitDocument([FromBody] SubmitDocumentRequest request)
    {
        var userId = GetUserId();
        var command = new SubmitDocumentCommand(userId, request.DocumentType, request.FileUrl);
        var result = await _kycService.SubmitDocumentAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    [HttpGet("documents")]
    [ProducesResponseType(typeof(IReadOnlyList<KycDocumentResult>), 200)]
    public async Task<IActionResult> GetDocuments()
    {
        var userId = GetUserId();
        var result = await _kycService.GetUserDocumentsAsync(userId);

        return Ok(result.Value ?? []);
    }

    [HttpGet("status")]
    [ProducesResponseType(200)]
    public async Task<IActionResult> GetStatus()
    {
        var userId = GetUserId();

        // First check the user's actual KYCStatus from the identity store
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is not null && user.KYCStatus == Shared.Enums.KYCStatus.Verified)
        {
            return Ok(new { status = "Verified", documents = Array.Empty<object>() });
        }

        var documents = await _kycService.GetUserDocumentsAsync(userId);
        if (documents.IsFailure)
            return Ok(new { status = user?.KYCStatus.ToString() ?? "NotSubmitted", documents = Array.Empty<object>() });

        var docs = documents.Value!;

        var hasVerified = docs.Any(d => d.Status == "Verified");
        var hasPending = docs.Any(d => d.Status == "Pending");
        var hasRejected = docs.Any(d => d.Status == "Rejected");
        var hasExpired = docs.Any(d => d.Status == "Expired");

        // Prefer the user's KYCStatus if it's more advanced than document-based inference
        var userStatus = user?.KYCStatus.ToString() ?? string.Empty;
        var overallStatus = hasVerified ? "Verified" :
                            hasPending ? "Pending" :
                            hasRejected ? "Rejected" :
                            hasExpired ? "Expired" :
                            docs.Count == 0 ? (userStatus == "Pending" ? "Pending" : "NotSubmitted") :
                            "NotSubmitted";

        return Ok(new { status = overallStatus, documents = docs });
    }

    /// <summary>
    /// Returns the detailed KYC component verification status for the authenticated user.
    /// Shows which components (NIN, Phone, Face Match, BVN) have been verified and
    /// the resulting trust score breakdown.
    /// </summary>
    [HttpGet("verification-status")]
    [ProducesResponseType(200)]
    public async Task<IActionResult> GetVerificationStatus()
    {
        var userId = GetUserId();
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
            return NotFound(new ErrorResponse("User not found", 404));

        var bankAccountAdded = !string.IsNullOrEmpty(user.BankAccountNumber);
        var currentBuyerScore = KycScoreCalculator.CalculateBuyerScore(
            user.NinVerified, user.FaceMatched,
            user.PhoneVerified, user.EmailVerified,
            user.BvnVerified, bankAccountAdded);

        // §EscrowId disclosure: only expose Escrow IDs once verification is complete
        // (BVN verified + payout bank account supplied). Withheld until then.
        // Single source of truth: ApplicationUser.HasCompleteKycComponents.
        var verificationComplete = user.HasCompleteKycComponents;

        // Self-heal: report (and persist) the EFFECTIVE status derived from components —
        // mirrors AuthService.GetProfileAsync. A user who completed KYC (BVN + payout bank
        // account) but whose stored KYCStatus lags must NEVER render "Incomplete": this is
        // the mobile 'loses KYC verification' bug (mobile KYC reads this endpoint while the
        // web profile self-heals). Reuse the write path's TryCompleteKycFromComponents so
        // the promote also mints the single EscrowIdentityId — a self-healed user must
        // never end up "Verified but ID-less" (escrow-gated flows block such users). Admin-granted
        // Verified is never demoted. Best-effort persist so a failure can never fail the read.
        if (verificationComplete && user.KYCStatus != KYCStatus.Verified)
        {
            try
            {
                await TryCompleteKycFromComponents(user);
            }
            catch (Exception ex)
            {
                // Deliberately broad: a status read must never fail because the
                // self-heal persistence did. The effective status is still reported below.
                _logger.LogWarning(ex,
                    "Failed to persist self-healed KYC status for user {UserId} — status still reported correctly",
                    userId);
            }
        }

        var effectiveKycStatus = user.EffectiveKycStatus;
        // One logical escrow identity per user (spec §2.1): disclosed only once
        // verification is complete. buyerEscrowId no longer exists — the role
        // (buyer/seller) belongs to the transaction, not the user's identity.
        var escrowId = effectiveKycStatus == KYCStatus.Verified ? user.EscrowIdentityId : null;

        return Ok(new
        {
            ninVerified = user.NinVerified,
            ninVerificationRef = user.NinVerificationRef,
            emailVerified = user.EmailVerified,
            phoneVerified = user.PhoneVerified,
            faceMatched = user.FaceMatched,
            faceMatchRef = user.FaceMatchRef,
            bvnVerified = user.BvnVerified,
            bvnVerificationRef = user.BvnVerificationRef,
            bankName = user.BankName,
            bankAccountNumber = user.BankAccountNumber?.Length >= 4 ? "****" + user.BankAccountNumber[^4..] : "****",
            bankAccountName = user.BankAccountName,
            trustScore = currentBuyerScore,
            buyerTrustScore = currentBuyerScore,
            kycStatus = effectiveKycStatus.ToString(),
            hasEscrowId = !string.IsNullOrEmpty(escrowId),
            escrowId = escrowId,
            credentialVersion = user.CredentialVersion,
            scoring = new
            {
                ninLiveness = user.NinVerified && user.FaceMatched ? KycScoreCalculator.NinPlusLivenessScore : 0,
                phoneEmail = user.PhoneVerified && user.EmailVerified ? KycScoreCalculator.PhonePlusEmailScore : 0,
                bvn = user.BvnVerified ? KycScoreCalculator.BvnScore : 0,
                bankAccount = bankAccountAdded ? KycScoreCalculator.BankAccountScore : 0,
                total = KycScoreCalculator.MaxBuyerScore
            }
        });
    }

    /// <summary>
    /// Verifies the user's NIN via Prembly identity verification (separate calls).
    /// Falls back to VerifyNinAsync for backward compatibility.
    /// For better performance, use the combined NIN+Face endpoint (verify-nin-with-face).
    /// </summary>
    [HttpPost("verify-nin")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> VerifyNin([FromBody] VerifyNinRequest request)
    {
        var userId = GetUserId();
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
            return BadRequest(new ErrorResponse("User not found", 400));

        if (user.NinVerified)
            return Ok(new { message = "NIN already verified", verificationRef = user.NinVerificationRef });

        // If a selfie is provided, use the combined NIN+Face endpoint for performance
        if (!string.IsNullOrWhiteSpace(request.SelfieUrl))
        {
            return await VerifyNinWithFaceInternal(user, request.NinNumber, request.SelfieUrl);
        }

        // Verify NIN only (no selfie)
        var ninResult = await _identityVendor.VerifyNinAsync(request.NinNumber);
        if (!ninResult.IsVerified)
        {
            _logger.LogWarning("NIN verification failed for user {UserId}: {Error}",
                userId, ninResult.ErrorMessage);
            return BadRequest(new ErrorResponse(ninResult.ErrorMessage ?? "NIN verification failed. Check the number and try again.", 400));
        }

        // Update user record
        user.NinVerified = true;
        user.NinVerificationRef = ninResult.VerificationReference;

        // Backfill the user's name from the NIN verification result if it
        // is still the registration placeholder ("User" / empty). This can
        // happen when the vendor was unavailable during registration.
        BackfillNameFromVendorResult(user, ninResult.FirstName, ninResult.LastName);

        await RecalculateTrustScoresAsync(user);

        // Check if all components are now complete
        await TryCompleteKycFromComponents(user);

        _logger.LogInformation("NIN verified for user {UserId}, buyer trust score: {Score}",
            userId, user.BuyerTrustScore);

        return Ok(new
        {
            message = "NIN verified successfully",
            verificationRef = ninResult.VerificationReference,
            faceMatched = user.FaceMatched,
            trustScore = user.BuyerTrustScore
        });
    }

    /// <summary>
    /// Combined NIN + Face Match verification in a single API call.
    /// Performance optimization — reduces API calls from 2 to 1.
    /// </summary>
    [HttpPost("verify-nin-with-face")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> VerifyNinWithFace([FromBody] VerifyNinWithFaceRequest request)
    {
        var userId = GetUserId();
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
            return BadRequest(new ErrorResponse("User not found", 400));

        // Do not short-circuit on stored FaceMatched: older records may have been
        // marked before the current liveness + 80% policy. Re-run the biometric
        // checks so every successful request satisfies the current contract.
        return await VerifyNinWithFaceInternal(user, request.NinNumber, request.SelfieUrl, request.DateOfBirth);
    }

    /// <summary>
    /// Shared handler for combined NIN+Face verification logic.
    /// Used by both verify-nin (with SelfieUrl) and verify-nin-with-face endpoints.
    /// </summary>
    /// <summary>
    /// Recalculates both buyer and seller trust scores after a verification event.
    /// Updates BuyerTrustScore, TrustScore (seller), and persists to DB.
    /// </summary>
    private async Task RecalculateTrustScoresAsync(ApplicationUser user)
    {
        var bankAccountAdded = !string.IsNullOrEmpty(user.BankAccountNumber);

        // Buyer trust score (0-40 max): NIN+liveness + phone+email + BVN+bank
        user.BuyerTrustScore = KycScoreCalculator.CalculateBuyerScore(
            user.NinVerified, user.FaceMatched,
            user.PhoneVerified, user.EmailVerified,
            user.BvnVerified, bankAccountAdded);

        // TrustScore (seller) includes all buyer components + KYB when verified
        // Default to buyer score until KYB is implemented
        user.TrustScore = user.BuyerTrustScore;

        try
        {
            await _userManager.UpdateAsync(user);
        }
        catch (DbUpdateConcurrencyException)
        {
            _logger.LogInformation(
                "Concurrency conflict in RecalculateTrustScoresAsync for user {UserId}. Reloading and retrying...",
                user.Id);
            var freshUser = await _userManager.FindByIdAsync(user.Id.ToString());
            if (freshUser is null)
            {
                _logger.LogWarning(
                    "User {UserId} not found during concurrency retry in RecalculateTrustScoresAsync",
                    user.Id);
                return;
            }

            // Reapply all pending changes from the original user to the fresh user
            freshUser.NinVerified = user.NinVerified;
            freshUser.FaceMatched = user.FaceMatched;
            freshUser.PhoneVerified = user.PhoneVerified;
            freshUser.EmailVerified = user.EmailVerified;
            freshUser.BvnVerified = user.BvnVerified;
            freshUser.NinVerificationRef = user.NinVerificationRef;
            freshUser.BvnVerificationRef = user.BvnVerificationRef;
            freshUser.FaceMatchRef = user.FaceMatchRef;
            freshUser.KYCStatus = user.KYCStatus;
            freshUser.EscrowIdentityId = user.EscrowIdentityId;
            freshUser.CredentialVersion = user.CredentialVersion;
            freshUser.BankName = user.BankName;
            freshUser.BankAccountNumber = user.BankAccountNumber;
            freshUser.BankAccountName = user.BankAccountName;
            freshUser.BankVerificationRef = user.BankVerificationRef;
            freshUser.TrustScore = user.TrustScore;
            freshUser.BuyerTrustScore = user.BuyerTrustScore;
            freshUser.NinVerifiedOptimized = user.NinVerifiedOptimized;
            freshUser.BvnVerifiedOptimized = user.BvnVerifiedOptimized;

            await _userManager.UpdateAsync(freshUser);
        }
    }

    /// <summary>
    /// Attempts to update the user, retrying once on DbUpdateConcurrencyException
    /// by reloading the user from the database and reapplying the changes.
    /// </summary>
    private async Task UpdateUserWithRetryAsync(ApplicationUser user, Action<ApplicationUser> applyChanges)
    {
        try
        {
            await _userManager.UpdateAsync(user);
        }
        catch (DbUpdateConcurrencyException)
        {
            _logger.LogInformation(
                "Concurrency conflict updating user {UserId}. Reloading and retrying...",
                user.Id);
            var freshUser = await _userManager.FindByIdAsync(user.Id.ToString());
            if (freshUser is not null)
            {
                applyChanges(freshUser);
                await _userManager.UpdateAsync(freshUser);
            }
            else
            {
                _logger.LogWarning(
                    "User {UserId} not found during concurrency retry",
                    user.Id);
            }
        }
    }

    private async Task<IActionResult> VerifyNinWithFaceInternal(
        ApplicationUser user, string ninNumber, string selfieUrl, string? dateOfBirth = null)
    {
        var userId = user.Id;

        var liveness = await _identityVendor.FaceLivelinessCheckAsync(selfieUrl);
        if (!liveness.IsAlive)
        {
            return BadRequest(new ErrorResponse(
                liveness.ErrorMessage ?? "Liveness verification failed. Please use a live, clear selfie.", 400));
        }

        var combinedResult = await _identityVendor.VerifyNinWithFaceAsync(ninNumber, selfieUrl, dateOfBirth);
        if (!combinedResult.IsVerified)
        {
            _logger.LogWarning("Combined NIN+Face verification failed for user {UserId}: {Error}",
                userId, combinedResult.ErrorMessage);
            return BadRequest(new ErrorResponse(
                combinedResult.ErrorMessage ?? "NIN+Face verification failed. Check the number and try again.", 400));
        }

        // Update user record with NIN verification
        user.NinVerified = true;
        user.NinVerificationRef = combinedResult.VerificationReference;

        // Backfill the user's name from the NIN+Face verification result.
        BackfillNameFromVendorResult(user, combinedResult.FirstName, combinedResult.LastName);

        // The contract threshold is a hard gate, not just a display hint.
        if (!combinedResult.FaceMatchConfidence.HasValue ||
            combinedResult.FaceMatchConfidence < AcceptanceUsageContract.FaceMatchMinimumPercent / 100d)
        {
            return BadRequest(new ErrorResponse(
                $"Face match must meet the minimum {AcceptanceUsageContract.FaceMatchMinimumPercent}% threshold.", 400));
        }

        user.FaceMatched = true;
        user.FaceMatchRef = $"{combinedResult.VerificationReference}-FACE";

        // Mark as optimized (combined endpoint was used)
        user.NinVerifiedOptimized = true;

        await RecalculateTrustScoresAsync(user);

        // Check if all components are now complete
        await TryCompleteKycFromComponents(user);

        _logger.LogInformation(
            "Combined NIN+Face verified for user {UserId}, buyer trust score: {Score}, face confidence: {Confidence}",
            userId, user.BuyerTrustScore, combinedResult.FaceMatchConfidence);

        return Ok(new
        {
            message = "NIN+Face verified successfully",
            verificationRef = combinedResult.VerificationReference,
            faceMatched = user.FaceMatched,
            faceMatchConfidence = combinedResult.FaceMatchConfidence,
            trustScore = user.BuyerTrustScore,
            optimized = true // Indicates this was a single combined API call
        });
    }

    /// <summary>
    /// Verifies the user's face match / liveness check via Prembly.
    /// Compares a selfie against the photo from NIN records.
    /// </summary>
    [HttpPost("verify-face")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> VerifyFaceMatch([FromBody] VerifyFaceMatchRequest request)
    {
        var userId = GetUserId();
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
            return BadRequest(new ErrorResponse("User not found", 400));

        if (string.IsNullOrWhiteSpace(user.NinVerificationRef))
            return BadRequest(new ErrorResponse("NIN must be verified before face match. Complete NIN verification first.", 400));

        if (string.IsNullOrWhiteSpace(request.ReferenceImageUrl))
            return BadRequest(new ErrorResponse("Reference image URL is required for face matching", 400));

        var liveness = await _identityVendor.FaceLivelinessCheckAsync(request.SelfieUrl);
        if (!liveness.IsAlive)
        {
            return BadRequest(new ErrorResponse(
                liveness.ErrorMessage ?? "Liveness verification failed. Please use a live, clear selfie.", 400));
        }

        var faceMatch = await _identityVendor.VerifyFaceMatchAsync(request.SelfieUrl, request.ReferenceImageUrl);
        if (!faceMatch.IsMatch || faceMatch.ConfidenceScore < AcceptanceUsageContract.FaceMatchMinimumPercent / 100d)
        {
            _logger.LogWarning("Face match failed for user {UserId}: confidence={Confidence}",
                userId, faceMatch.ConfidenceScore);
            return BadRequest(new ErrorResponse(
                faceMatch.ErrorMessage ?? "Face match verification failed. Please try again with a clear photo.", 400));
        }

        user.FaceMatched = true;
        user.FaceMatchRef = faceMatch.VerificationReference;

        await RecalculateTrustScoresAsync(user);

        // Check if all components are now complete
        await TryCompleteKycFromComponents(user);

        _logger.LogInformation("Face match verified for user {UserId}, buyer trust score: {Score}",
            userId, user.BuyerTrustScore);

        return Ok(new
        {
            message = "Face match verified successfully",
            verificationRef = faceMatch.VerificationReference,
            confidence = faceMatch.ConfidenceScore,
            trustScore = user.BuyerTrustScore
        });
    }

    /// <summary>
    /// Verifies the user's BVN via Prembly identity verification.
    /// BVN verification contributes 50 points to the trust score.
    /// If a selfie URL is provided, uses the combined BVN+Face endpoint.
    /// Requires explicit authorization (<c>consentToBvnVerification</c>) — declined with 400 otherwise.
    /// </summary>
    [HttpPost("verify-bvn")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> VerifyBvn([FromBody] VerifyBvnRequest request)
    {
        var userId = GetUserId();
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
            return BadRequest(new ErrorResponse("User not found", 400));

        if (user.BvnVerified)
            return Ok(new { message = "BVN already verified", verificationRef = user.BvnVerificationRef });

        // Explicit authorization gate: sending the BVN to a third-party identity partner
        // requires recorded consent — mirrors the NIN registration consent gate (§3.3).
        if (!request.ConsentToBvnVerification)
        {
            _logger.LogWarning("BVN verification declined for user {UserId}: missing explicit authorization", userId);
            return BadRequest(new ErrorResponse(
                "BVN verification requires your explicit authorization. Please tick the consent box and try again.", 400));
        }
        _logger.LogInformation("Explicit authorization recorded for BVN verification of user {UserId}", userId);

        // If selfie URL is provided, use the combined BVN+Face endpoint for liveness check
        if (!string.IsNullOrWhiteSpace(request.SelfieUrl))
        {
            return await VerifyBvnWithFaceInternal(user, request.BvnNumber, request.SelfieUrl);
        }

        // Verify BVN only (no selfie)
        var bvnResult = await _identityVendor.VerifyBvnAsync(request.BvnNumber);
        if (!bvnResult.IsVerified)
        {
            _logger.LogWarning("BVN verification failed for user {UserId}: {Error}",
                userId, bvnResult.ErrorMessage);
            return BadRequest(new ErrorResponse(bvnResult.ErrorMessage ?? "BVN verification failed. Check the number and try again.", 400));
        }

        user.BvnVerified = true;
        user.BvnVerificationRef = bvnResult.VerificationReference;

        // Backfill the user's name from the BVN verification result if it
        // is still the registration placeholder ("User" / empty).
        BackfillNameFromVendorResult(user, bvnResult.FirstName, bvnResult.LastName);

        await RecalculateTrustScoresAsync(user);

        // Check if all components are now complete
        await TryCompleteKycFromComponents(user);

        _logger.LogInformation("BVN verified for user {UserId}, buyer trust score: {Score}",
            userId, user.BuyerTrustScore);

        return Ok(new
        {
            message = "BVN verified successfully",
            verificationRef = bvnResult.VerificationReference,
            faceMatched = user.FaceMatched,
            trustScore = user.BuyerTrustScore,
            canAddBankAccount = true
        });
    }

    /// <summary>
    /// Combined BVN + Face Match verification in a single API call.
    /// Performance optimization — reduces API calls from 2 to 1.
    /// Requires explicit authorization (<c>consentToBvnVerification</c>) — declined with 400 otherwise.
    /// </summary>
    [HttpPost("verify-bvn-with-face")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> VerifyBvnWithFace([FromBody] VerifyBvnWithFaceRequest request)
    {
        var userId = GetUserId();
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
            return BadRequest(new ErrorResponse("User not found", 400));

        // Do not short-circuit on stored FaceMatched: older records may have been
        // marked before the current liveness + 80% policy. Re-run the biometric
        // checks so every successful request satisfies the current contract.

        // Explicit authorization gate — sending the BVN (+ selfie) to a third-party
        // identity partner requires recorded consent.
        if (!request.ConsentToBvnVerification)
        {
            _logger.LogWarning("BVN+Face verification declined for user {UserId}: missing explicit authorization", userId);
            return BadRequest(new ErrorResponse(
                "BVN verification requires your explicit authorization. Please tick the consent box and try again.", 400));
        }
        _logger.LogInformation("Explicit authorization recorded for BVN+Face verification of user {UserId}", userId);

        return await VerifyBvnWithFaceInternal(user, request.BvnNumber, request.SelfieUrl);
    }

    /// <summary>
    /// Shared handler for combined BVN+Face verification logic.
    /// Used by both verify-bvn (with SelfieUrl) and verify-bvn-with-face endpoints.
    /// </summary>
    private async Task<IActionResult> VerifyBvnWithFaceInternal(
        ApplicationUser user, string bvnNumber, string selfieUrl)
    {
        var userId = user.Id;

        var liveness = await _identityVendor.FaceLivelinessCheckAsync(selfieUrl);
        if (!liveness.IsAlive)
        {
            return BadRequest(new ErrorResponse(
                liveness.ErrorMessage ?? "Liveness verification failed. Please use a live, clear selfie.", 400));
        }

        var combinedResult = await _identityVendor.VerifyBvnWithFaceAsync(bvnNumber, selfieUrl);
        if (!combinedResult.IsVerified)
        {
            _logger.LogWarning("Combined BVN+Face verification failed for user {UserId}: {Error}",
                userId, combinedResult.ErrorMessage);
            return BadRequest(new ErrorResponse(
                combinedResult.ErrorMessage ?? "BVN+Face verification failed. Check the number and try again.", 400));
        }        // Update user record with BVN verification
        user.BvnVerified = true;
        user.BvnVerificationRef = combinedResult.VerificationReference;

        // Backfill the user's name from the combined BVN+Face result.
        BackfillNameFromVendorResult(user, combinedResult.FirstName, combinedResult.LastName);

        // The contract threshold is a hard gate, not just a display hint.
        if (!combinedResult.FaceMatchConfidence.HasValue ||
            combinedResult.FaceMatchConfidence < AcceptanceUsageContract.FaceMatchMinimumPercent / 100d)
        {
            return BadRequest(new ErrorResponse(
                $"Face match must meet the minimum {AcceptanceUsageContract.FaceMatchMinimumPercent}% threshold.",
                400));
        }

        user.FaceMatched = true;
        user.FaceMatchRef = $"{combinedResult.VerificationReference}-FACE";

        // Mark as optimized (combined endpoint was used)
        user.BvnVerifiedOptimized = true;

        await RecalculateTrustScoresAsync(user);

        // Check if all components are now complete
        await TryCompleteKycFromComponents(user);

        _logger.LogInformation(
            "Combined BVN+Face verified for user {UserId}, buyer trust score: {Score}, face confidence: {Confidence}",
            userId, user.BuyerTrustScore, combinedResult.FaceMatchConfidence);

        return Ok(new
        {
            message = "BVN+Face verified successfully",
            verificationRef = combinedResult.VerificationReference,
            faceMatched = user.FaceMatched,
            faceMatchConfidence = combinedResult.FaceMatchConfidence,
            trustScore = user.BuyerTrustScore,
            canAddBankAccount = true,
            optimized = true // Indicates this was a single combined API call
        });
    }

    /// <summary>
    /// Verifies and stores the user's payout bank account via Prembly.
    /// Uses the /verification/bank_account/basic endpoint to resolve
    /// the account name from the account number and bank code.
    /// Requires explicit authorization (<c>consentToBankVerification</c>) — declined with 400 otherwise.
    /// </summary>
    [HttpPost("bank-account")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SetBankAccount([FromBody] SetBankAccountRequest request)
    {
        var userId = GetUserId();
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
            return BadRequest(new ErrorResponse("User not found", 400));

        if (!user.BvnVerified)
            return BadRequest(new ErrorResponse("BVN verification is required before adding a bank account. Please verify your BVN first.", 400));

        // Explicit authorization gate: linking a payout account is sensitive — the backend
        // records the consent before storing bank details.
        if (!request.ConsentToBankVerification)
        {
            _logger.LogWarning("Bank account setup declined for user {UserId}: missing explicit authorization", userId);
            return BadRequest(new ErrorResponse(
                "Adding a payout bank account requires your explicit authorization. Please tick the consent box and try again.", 400));
        }
        _logger.LogInformation("Explicit authorization recorded for payout bank account setup of user {UserId}", userId);

        // Resolve bank code from bank name, then verify via Prembly
        if (!BankCodeMap.TryGetValue(request.BankName, out var bankCode))
            return BadRequest(new ErrorResponse($"Unrecognized bank: {request.BankName}. Please select from the list.", 400));

        var verification = await _identityVendor.VerifyBankAccountAsync(request.AccountNumber, bankCode);

        if (!verification.IsVerified)
        {
            _logger.LogWarning("Bank account verification failed for user {UserId}: {Error}",
                userId, verification.ErrorMessage);
            return BadRequest(new ErrorResponse(
                verification.ErrorMessage ?? "Bank account verification failed. Please check the account number and try again.", 400));
        }

        // Settlement rule: The name on the payout bank account MUST match
        // the name on the user's verified BVN/NIN record. We use a word-overlap
        // comparison (not exact match) to handle middle names, initials, and
        // name ordering differences (e.g., "John Michael Smith" vs "John Smith").
        // This rule is only meaningful against a REAL bank-account lookup. Simulated
        // (mock) vendors fabricate the account name from the account number, so we
        // skip the strict match there and trust the user-provided account name.
        var resolvedAccountName = verification.IsMock
            ? request.AccountName?.Trim()
            : (verification.AccountName?.Trim() ?? request.AccountName?.Trim());

        // Safety net: if the user's name is still the registration placeholder
        // ("User" / empty), backfill from the bank account verification result.
        // This handles the case where the NIN vendor was unavailable during
        // registration AND the user skipped NIN/BVN re-verification in the KYC flow.
        BackfillNameFromVendorResult(user, resolvedAccountName);

        var userFullName = $"{user.FirstName} {user.LastName}".Trim();

        if (!verification.IsMock &&
            !string.IsNullOrWhiteSpace(resolvedAccountName) && !string.IsNullOrWhiteSpace(userFullName))
        {
            // Split both names into words and check word overlap
            var bankWords = resolvedAccountName
                .Split([' ', '.', '-', '_', '\t'], StringSplitOptions.RemoveEmptyEntries)
                .Select(w => w.Trim().ToLowerInvariant())
                .Where(w => w.Length > 1)
                .ToHashSet();
            var userWords = userFullName
                .Split([' ', '.', '-', '_', '\t'], StringSplitOptions.RemoveEmptyEntries)
                .Select(w => w.Trim().ToLowerInvariant())
                .Where(w => w.Length > 1)
                .ToHashSet();

            var commonWords = bankWords.Intersect(userWords).Count();
            var minRequired = Math.Min(bankWords.Count, userWords.Count);

            // Require at least 50% word overlap, or both names' words are subsets of each other
            bool namesMatch = commonWords >= Math.Max(minRequired / 2, 1);

            if (!namesMatch)
            {
                _logger.LogWarning(
                    "Bank account name mismatch for user {UserId}: bank=\"{BankName}\" vs user=\"{UserName}\" " +
                    "(word overlap: {CommonWords}/{MinRequired})",
                    userId, resolvedAccountName, userFullName, commonWords, minRequired);

                return BadRequest(new ErrorResponse(
                    "Bank account name mismatch. The name on the bank account does not match " +
                    "your verified identity name. Please use a bank account registered under your " +
                    "verified identity. If you believe this is an error, contact support.", 400));
            }
        }

        user.BankName = request.BankName;
        user.BankAccountNumber = _piiEncryption.Encrypt(request.AccountNumber!);
        user.BankAccountNumberHash = string.IsNullOrEmpty(request.AccountNumber)
            ? null
            : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(request.AccountNumber)));
        user.BankAccountName = resolvedAccountName ?? $"{user.FirstName} {user.LastName}";
        user.BankVerificationRef = verification.VerificationReference ?? $"BANK-{Guid.NewGuid():N}"[..20];

        await _userManager.UpdateAsync(user);

        // After bank account is added, check if ALL components are now complete.
        // If so, auto-promote KYC status and generate the single EscrowIdentityId.
        await TryCompleteKycFromComponents(user);

        _logger.LogInformation("Bank account verified for user {UserId}: {Bank} {Account} as {Name}",
            userId, request.BankName,
            request.AccountNumber?.Length >= 4 ? "****" + request.AccountNumber[^4..] : "****",
            verification.AccountName);

        return Ok(new
        {
            message = "Bank account verified successfully.",
            bankName = user.BankName,
            bankAccountNumber = user.BankAccountNumber?.Length >= 4 ? "****" + user.BankAccountNumber[^4..] : "****",
            bankAccountName = user.BankAccountName,
            verificationRef = user.BankVerificationRef,
            isVerified = true,
            kycStatus = user.KYCStatus.ToString(),
            // Verification is complete now that the bank account is set — IDs may be disclosed
            escrowId = user.EscrowIdentityId,
            credentialVersion = user.CredentialVersion
        });
    }

    // Simplified bank code mapping for common Nigerian banks
    private static readonly Dictionary<string, string> BankCodeMap = new()
    {
        ["Access Bank"] = "044",
        ["Citibank"] = "023",
        ["Ecobank"] = "050",
        ["Fidelity Bank"] = "070",
        ["First Bank"] = "011",
        ["First City Monument Bank (FCMB)"] = "214",
        ["Globus Bank"] = "001",
        ["GTBank"] = "058",
        ["Heritage Bank"] = "030",
        ["Jaiz Bank"] = "301",
        ["Keystone Bank"] = "082",
        ["Kuda Bank"] = "502",
        ["Moniepoint"] = "505",
        ["OPay"] = "504",
        ["Polaris Bank"] = "076",
        ["Providus Bank"] = "101",
        ["Stanbic IBTC Bank"] = "221",
        ["Standard Chartered"] = "068",
        ["Sterling Bank"] = "232",
        ["Suntrust Bank"] = "100",
        ["Titan Trust Bank"] = "102",
        ["Union Bank"] = "032",
        ["United Bank for Africa (UBA)"] = "033",
        ["Unity Bank"] = "215",
        ["VFD Microfinance Bank"] = "503",
        ["Wema Bank"] = "035",
        ["Zenith Bank"] = "057",
    };

    /// <summary>
    /// Resubmit a rejected or expired KYC document. Creates a new document record
    /// linked to the original for audit trail, with status Pending for re-review.
    /// </summary>
    [HttpPost("documents/{documentId:guid}/resubmit")]
    [ProducesResponseType(typeof(KycDocumentResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ResubmitDocument(Guid documentId, [FromBody] SubmitDocumentRequest request)
    {
        var userId = GetUserId();
        var command = new ResubmitDocumentCommand(userId, documentId, request.DocumentType, request.FileUrl);
        var result = await _kycService.ResubmitDocumentAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is not null && user.KYCStatus != KYCStatus.Pending)
        {
            user.KYCStatus = KYCStatus.Pending;
            await UpdateUserWithRetryAsync(user, freshUser =>
            {
                freshUser.KYCStatus = KYCStatus.Pending;
            });
        }

        return Ok(result.Value);
    }

    [HttpPost("review/{documentId:guid}")]
    [Authorize(Policy = "AdminKYC")]
    [ProducesResponseType(typeof(KycDocumentResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ReviewDocument(Guid documentId, [FromBody] ReviewDocumentRequest request)
    {
        var reviewerId = GetUserId();
        var command = new ReviewDocumentCommand(documentId, reviewerId, request.Approved, request.RejectionReason, request.Notes);
        var result = await _kycService.ReviewDocumentAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        if (request.Approved && result.Value is not null)
            await AutoPromoteKycIfComplete(result.Value.UserId);

        if (!request.Approved && result.Value is not null)
            await AutoDemoteKycOnRejection(result.Value.UserId);

        return Ok(result.Value);
    }

    /// <summary>
    /// Checks whether the user has at least one KYC component partially verified.
    /// Used to promote KYCStatus from NotSubmitted to Pending (Incomplete).
    /// </summary>
    private static bool HasAnyKycProgress(ApplicationUser user)
    {
        return user.NinVerified
            || user.BvnVerified
            || user.FaceMatched
            || !string.IsNullOrEmpty(user.BankAccountNumber);
    }

    /// <summary>
    /// Checks whether the user has completed the required KYC component verifications.
    /// Single source of truth: <see cref="ApplicationUser.HasCompleteKycComponents"/>
    /// (BVN verified + payout bank account supplied). NIN and Face Match provide
    /// additional scoring layers but don't block KYC completion.
    /// </summary>
    private static bool AreComponentsComplete(ApplicationUser user) =>
        user.HasCompleteKycComponents;

    /// <summary>
    /// Manages KYC status progression based on component verification state:
    /// - If all components complete: promotes to Verified, generates EscrowIds
    /// - If partial progress: sets to Pending (shown as "Incomplete" in UI)
    /// - If no progress: stays at NotSubmitted
    /// </summary>
    private async Task TryCompleteKycFromComponents(ApplicationUser user)
    {
        if (user.KYCStatus == KYCStatus.Verified)
            return;

        if (!AreComponentsComplete(user))
        {
            // Partial progress — set to Pending (shown as "Incomplete" in admin UI)
            if (HasAnyKycProgress(user) && user.KYCStatus != KYCStatus.Pending)
            {
                user.KYCStatus = KYCStatus.Pending;
                await UpdateUserWithRetryAsync(user, freshUser =>
                {
                    freshUser.KYCStatus = KYCStatus.Pending;
                });
                _logger.LogInformation("KYC status set to Pending (Incomplete) for user {UserId} — partial component verification detected", user.Id);
            }
            return;
        }

        user.KYCStatus = KYCStatus.Verified;
        await RecalculateTrustScoresAsync(user);

        // Mint the single escrow identity at KYC completion (spec §2.1) — the same
        // identity serves buyer and seller roles; there is no separate buyer ID.
        // §28 audit trail: escrow identity creation is a one-time event worth a tamper-
        // evident row in the hash-chained audit log.
        string? previouslyExistingId = user.EscrowIdentityId;
        if (string.IsNullOrEmpty(user.EscrowIdentityId))
        {
            user.EscrowIdentityId = EscrowIdGenerator.Generate();
        }

        var escrowIdentityId = user.EscrowIdentityId;
        await UpdateUserWithRetryAsync(user, freshUser =>
        {
            freshUser.KYCStatus = KYCStatus.Verified;
            freshUser.EscrowIdentityId = escrowIdentityId;
        });

        // §28: record escrow-identity creation when the ID was minted now (not pre-
        // existing). Best-effort through the same AdminRepository sink as R-6 — audit
        // failure never fails the user's KYC completion.
        if (previouslyExistingId is null)
        {
            try
            {
                await _adminAudit.AddAuditLogAsync(new PayGuard.Admin.Domain.AuditLog(
                    adminId: user.Id,
                    action: "EscrowIdentityCreated",
                    entityType: "User",
                    entityId: user.Id.ToString(),
                    details: $"escrowIdentityId={escrowIdentityId}",
                    actorType: "User",
                    onBehalfOfUserId: null));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Failed to write EscrowIdentityCreated audit row for user {UserId}", user.Id);
            }
        }

        _logger.LogInformation(
            "KYC auto-completed from component verification for user {UserId}: " +
            "EscrowIdentityId={EscrowIdentityId}, CredentialVersion={CredentialVersion}",
            user.Id, user.EscrowIdentityId, user.CredentialVersion);
    }

    private async Task AutoPromoteKycIfComplete(Guid userId)
    {
        var documents = await _kycService.GetUserDocumentsAsync(userId);
        if (documents.IsFailure || documents.Value is null || documents.Value.Count == 0)
            return;

        if (documents.Value.Any(d => d.Status == "Verified"))
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user is null || user.KYCStatus == KYCStatus.Verified)
                return;

            user.KYCStatus = KYCStatus.Verified;
            await RecalculateTrustScoresAsync(user);

            // Mint the single escrow identity at KYC completion (spec §2.1).
            string? previouslyExistingId = user.EscrowIdentityId;
            if (string.IsNullOrEmpty(user.EscrowIdentityId))
            {
                user.EscrowIdentityId = EscrowIdGenerator.Generate();
            }

            var escrowIdentityId = user.EscrowIdentityId;
            await UpdateUserWithRetryAsync(user, freshUser =>
            {
                freshUser.KYCStatus = KYCStatus.Verified;
                freshUser.EscrowIdentityId = escrowIdentityId;
            });

            // §28 audit trail: escrow-identity creation row when minted now.
            if (previouslyExistingId is null)
            {
                try
                {
                    await _adminAudit.AddAuditLogAsync(new PayGuard.Admin.Domain.AuditLog(
                        adminId: user.Id,
                        action: "EscrowIdentityCreated",
                        entityType: "User",
                        entityId: user.Id.ToString(),
                        details: $"escrowIdentityId={escrowIdentityId}",
                        actorType: "User",
                        onBehalfOfUserId: null));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex,
                        "Failed to write EscrowIdentityCreated audit row for user {UserId}", user.Id);
                }
            }
        }
    }

    private async Task AutoDemoteKycOnRejection(Guid userId)
    {
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null || user.KYCStatus == KYCStatus.Rejected)
            return;

        user.KYCStatus = KYCStatus.Rejected;
        await RecalculateTrustScoresAsync(user);
        await UpdateUserWithRetryAsync(user, freshUser =>
        {
            freshUser.KYCStatus = KYCStatus.Rejected;
        });
    }

    /// <summary>
    /// Emergency credential rotation (EscrowID_Hardening spec §7, §30). Increments the
    /// user's credentialVersion and revokes every outstanding (active) escrow link the
    /// user created under an older authorization version. The user's escrow identity
    /// is stable and does NOT change — a rotation is not a new identity, it invalidates
    /// the authorization state (link credentials) issued under the old version.
    /// Historical transactions are untouched (spec §7.4).
    ///
    /// Route naming per hardening roadmap R-5: this is a rotation of the rotatable
    /// authorization state (§7.3), not of the stable escrow identity (§3.2). The old
    /// `rotate-escrow-id` route name implied identity mutation and is retained only as
    /// a deprecated alias for existing mobile clients.
    /// </summary>
    [HttpPost("rotate-credentials")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public Task<IActionResult> RotateCredentials() => RotateEscrowIdCore();

    /// <summary>
    /// Deprecated alias for <see cref="RotateCredentials"/> (roadmap R-5). The name
    /// misdescribes the operation — the escrow identity never rotates; the
    /// credential/authorization version does. Remove once mobile clients migrate.
    /// </summary>
    [HttpPost("rotate-escrow-id")]
    [Obsolete("Use POST /api/v1/kyc/rotate-credentials (roadmap R-5). Retained as a deprecated alias for existing mobile clients.")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public Task<IActionResult> RotateEscrowId() => RotateEscrowIdCore();

    private async Task<IActionResult> RotateEscrowIdCore()
    {
        var userId = GetUserId();
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
            return BadRequest(new ErrorResponse("User not found", 400));

        if (string.IsNullOrEmpty(user.EscrowIdentityId))
            return BadRequest(new ErrorResponse(
                "No escrow identity to rotate — complete KYC verification first", 400));

        var oldVersion = user.CredentialVersion;
        var escrowIdentityId = user.EscrowIdentityId;

        // Increment the authorization version. The escrow identity itself is untouched.
        user.CredentialVersion = oldVersion + 1;
        await _userManager.UpdateAsync(user);

        // Revoke outstanding (active, not yet redeemed/expired/cancelled) escrow links
        // the user created under the previous authorization version. Best-effort: the
        // redemption path independently rejects stale-authorization links, so a revoke
        // failure can never leave a stale link redeemable.
        var newVersion = user.CredentialVersion;
        var revokedCount = 0;
        try
        {
            revokedCount = await _paymentLinkService.RevokeOutstandingLinksAsync(userId, newVersion);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Failed to revoke outstanding escrow links during rotation for user {UserId}",
                userId);
        }

        _logger.LogInformation(
            "Credential rotation for user {UserId}: version {OldVersion} -> {NewVersion}, " +
            "escrowIdentityId unchanged ({EscrowIdentityId}), {RevokedCount} outstanding escrow links revoked",
            userId, oldVersion, newVersion, escrowIdentityId, revokedCount);

        // Explicit domain audit event (roadmap R-6, spec §28): rotation is one of the
        // named audit events, and §27.12 requires user-initiated rotation to be
        // attributable to the acting user. The HTTP-middleware row ("POST {route}")
        // records only the transport fact; this row records the domain fact.
        await WriteRotationAuditAsync(userId, oldVersion, newVersion, revokedCount, escrowIdentityId);

        return Ok(new
        {
            message = "Credentials rotated successfully. All outstanding escrow links created under the previous authorization version have been revoked.",
            escrowId = user.EscrowIdentityId,
            credentialVersion = user.CredentialVersion
        });
    }

    /// <summary>
    /// Writes a hash-chained audit record for a credential rotation. Records the
    /// acting user (ActorType="User"), the old and new credential versions, the number
    /// of outstanding links revoked under the old version, and that the escrow identity
    /// itself was untouched — so an operator reviewing the chain can distinguish a
    /// user-initiated §7/§30 rotation from any future operator-initiated one (§27.12).
    /// Best-effort: audit failure must never fail the security operation itself.
    /// </summary>
    private async Task WriteRotationAuditAsync(
        Guid userId, int oldVersion, int newVersion, int revokedCount, string escrowIdentityId)
    {
        try
        {
            await _adminAudit.AddAuditLogAsync(new AuditLog(
                adminId: userId,
                action: "CredentialsRotated",
                entityType: "User",
                entityId: userId.ToString(),
                details: $"credentialVersion {oldVersion} -> {newVersion}; outstanding links revoked: {revokedCount}; escrowIdentityId unchanged",
                actorType: "User"));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Failed to write credential-rotation audit event for user {UserId}", userId);
        }
    }

    [HttpGet("pending")]
    [Authorize(Policy = "AdminKYC")]
    [ProducesResponseType(typeof(IReadOnlyList<KycDocumentResult>), 200)]
    public async Task<IActionResult> GetPendingReviews()
    {
        var result = await _kycService.GetPendingReviewsAsync();
        return Ok(result.Value ?? []);
    }

    /// <summary>
    /// Backfills the user's FirstName/LastName from vendor verification results
    /// when the name is still the registration placeholder ("User" / empty).
    /// This prevents bank-account name mismatch errors when the NIN vendor was
    /// unavailable during registration.
    /// </summary>
    private static void BackfillNameFromVendorResult(ApplicationUser user, string? vendorFirstName, string? vendorLastName)
    {
        // Only backfill if the name is still the registration placeholder
        bool isPlaceholder = user.FirstName == "User" || string.IsNullOrWhiteSpace(user.FirstName);
        if (!isPlaceholder) return;

        if (!string.IsNullOrWhiteSpace(vendorFirstName))
            user.FirstName = vendorFirstName;
        if (!string.IsNullOrWhiteSpace(vendorLastName))
            user.LastName = vendorLastName;
    }

    /// <summary>
    /// Overload for bank account backfill: splits a single full name string
    /// into first and last name components.
    /// </summary>
    private static void BackfillNameFromVendorResult(ApplicationUser user, string? resolvedFullName)
    {
        if (string.IsNullOrWhiteSpace(resolvedFullName)) return;

        bool isPlaceholder = user.FirstName == "User" || string.IsNullOrWhiteSpace(user.FirstName);
        if (!isPlaceholder) return;

        var parts = resolvedFullName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length >= 1)
            user.FirstName = parts[0];
        if (parts.Length >= 2)
            user.LastName = string.Join(' ', parts[1..]); // remaining parts as last name
    }
}

// ── KYC Verification Request DTOs ─────────────────────────────────────

public record VerifyNinRequest(
    [System.ComponentModel.DataAnnotations.Required,
     System.ComponentModel.DataAnnotations.StringLength(11, MinimumLength = 11,
         ErrorMessage = "NIN must be exactly 11 digits")]
    string NinNumber,
    string? SelfieUrl = null);

public record VerifyNinWithFaceRequest(
    [System.ComponentModel.DataAnnotations.Required,
     System.ComponentModel.DataAnnotations.StringLength(11, MinimumLength = 11,
         ErrorMessage = "NIN must be exactly 11 digits")]
    string NinNumber,
    [System.ComponentModel.DataAnnotations.Required,
     System.ComponentModel.DataAnnotations.Url]
    string SelfieUrl,
    string? DateOfBirth = null);

public record VerifyFaceMatchRequest(
    [System.ComponentModel.DataAnnotations.Required,
     System.ComponentModel.DataAnnotations.Url]
    string SelfieUrl,
    [System.ComponentModel.DataAnnotations.Required,
     System.ComponentModel.DataAnnotations.Url]
    string ReferenceImageUrl);

public record VerifyBvnRequest(
    [System.ComponentModel.DataAnnotations.Required,
     System.ComponentModel.DataAnnotations.StringLength(11, MinimumLength = 11,
         ErrorMessage = "BVN must be exactly 11 digits")]
    string BvnNumber,
    string? SelfieUrl = null,
    bool ConsentToBvnVerification = false);

public record VerifyBvnWithFaceRequest(
    [System.ComponentModel.DataAnnotations.Required,
     System.ComponentModel.DataAnnotations.StringLength(11, MinimumLength = 11,
         ErrorMessage = "BVN must be exactly 11 digits")]
    string BvnNumber,
    [System.ComponentModel.DataAnnotations.Required,
     System.ComponentModel.DataAnnotations.Url]
    string SelfieUrl,
    bool ConsentToBvnVerification = false);

public record SetBankAccountRequest(
    [System.ComponentModel.DataAnnotations.Required,
     System.ComponentModel.DataAnnotations.StringLength(100)]
    string BankName,
    [System.ComponentModel.DataAnnotations.Required,
     System.ComponentModel.DataAnnotations.StringLength(10, MinimumLength = 10,
         ErrorMessage = "Account number must be 10 digits")]
    string AccountNumber,
    [System.ComponentModel.DataAnnotations.StringLength(200)]
    string? AccountName = null,
    bool ConsentToBankVerification = false);
