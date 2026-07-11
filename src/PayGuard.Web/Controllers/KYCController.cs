using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Identity.Domain;
using PayGuard.KYC.Application;
using PayGuard.KYC.Infrastructure;
using PayGuard.Shared.Enums;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.DTOs;
using PayGuard.Web.DTOs;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Manages KYC (Know Your Customer) document submission, status tracking,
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

    public KYCController(KYCService kycService, UserManager<ApplicationUser> userManager)
    {
        _kycService = kycService;
        _userManager = userManager;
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
        var documents = await _kycService.GetUserDocumentsAsync(userId);
        if (documents.IsFailure)
            return Ok(new { status = "NotSubmitted", documents = Array.Empty<object>() });

        var docs = documents.Value!;

        // Determine overall KYC status from document states:
        // - If any doc is Pending (or resubmitted-pending) -> "Pending" (under review)
        // - If any doc is Rejected with NO pending resubmission -> "Rejected"
        // - If any doc is Expired with NO active docs -> "Expired" (needs resubmission)
        // - If all docs are Verified (none expired) -> "Verified"
        // - Otherwise -> "NotSubmitted"
        var hasPending = docs.Any(d => d.Status == "Pending");
        var hasRejected = docs.Any(d => d.Status == "Rejected");
        var hasExpired = docs.Any(d => d.Status == "Expired");
        var allVerified = docs.Where(d => d.Status != "Expired").All(d => d.Status == "Verified");
        var hasVerified = docs.Any(d => d.Status == "Verified");

        var overallStatus = hasPending ? "Pending" :
                            hasRejected && !hasPending ? "Rejected" :
                            hasExpired && !hasVerified && !hasPending ? "Expired" :
                            allVerified && hasVerified ? "Verified" :
                            docs.Count == 0 ? "NotSubmitted" :
                            hasVerified ? "Verified" :
                            "NotSubmitted";

        return Ok(new { status = overallStatus, documents = docs });
    }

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

        // Reset user's KYC status back to Pending since they've resubmitted
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is not null && user.KYCStatus != KYCStatus.Pending)
        {
            user.KYCStatus = KYCStatus.Pending;
            await _userManager.UpdateAsync(user);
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

        // If the document was approved, check if all user's documents are now verified
        // and auto-promote the user's KYC status if so
        if (request.Approved && result.Value is not null)
        {
            await AutoPromoteKycIfComplete(result.Value.UserId);
        }

        // If the document was rejected, auto-demote the user's KYC status to Rejected
        if (!request.Approved && result.Value is not null)
        {
            await AutoDemoteKycOnRejection(result.Value.UserId);
        }

        return Ok(result.Value);
    }

    /// <summary>
    /// Checks whether all KYC documents for a user are verified. If so, auto-promotes
    /// the user's KYCStatus to Verified and adjusts their TrustScore accordingly.
    /// </summary>
    private async Task AutoPromoteKycIfComplete(Guid userId)
    {
        var documents = await _kycService.GetUserDocumentsAsync(userId);
        if (documents.IsFailure || documents.Value is null || documents.Value.Count == 0)
            return;

        // Only promote if ALL documents are verified (none pending, none rejected)
        if (documents.Value.All(d => d.Status == "Verified"))
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user is null || user.KYCStatus == KYCStatus.Verified)
                return;

            user.KYCStatus = KYCStatus.Verified;
            user.TrustScore = Math.Min(user.TrustScore + 10, 100);
            await _userManager.UpdateAsync(user);
        }
    }

    /// <summary>
    /// When any KYC document is rejected, sets the user's KYCStatus to Rejected
    /// and decreases their TrustScore. A single rejection overrides all other documents.
    /// </summary>
    private async Task AutoDemoteKycOnRejection(Guid userId)
    {
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null || user.KYCStatus == KYCStatus.Rejected)
            return;

        user.KYCStatus = KYCStatus.Rejected;
        user.TrustScore = Math.Max(user.TrustScore - 10, 0);
        await _userManager.UpdateAsync(user);
    }

    [HttpGet("pending")]
    [Authorize(Policy = "AdminKYC")]
    [ProducesResponseType(typeof(IReadOnlyList<KycDocumentResult>), 200)]
    public async Task<IActionResult> GetPendingReviews()
    {
        var result = await _kycService.GetPendingReviewsAsync();
        return Ok(result.Value ?? []);
    }

}

