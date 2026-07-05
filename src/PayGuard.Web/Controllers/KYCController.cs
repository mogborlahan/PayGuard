using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayGuard.KYC.Application;
using PayGuard.KYC.Infrastructure;
using PayGuard.Shared.Extensions;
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

    public KYCController(KYCService kycService)
    {
        _kycService = kycService;
    }

    [HttpPost("documents")]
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
    public async Task<IActionResult> GetDocuments()
    {
        var userId = GetUserId();
        var result = await _kycService.GetUserDocumentsAsync(userId);

        return Ok(result.Value ?? []);
    }

    [HttpGet("status")]
    public async Task<IActionResult> GetStatus()
    {
        var userId = GetUserId();
        var documents = await _kycService.GetUserDocumentsAsync(userId);
        if (documents.IsFailure)
            return Ok(new { status = "NotSubmitted", documents = Array.Empty<object>() });

        var docs = documents.Value!;
        var overallStatus = docs.Any(d => d.Status == "Rejected") ? "Rejected" :
                            docs.All(d => d.Status == "Verified") ? "Verified" :
                            docs.Any(d => d.Status == "Pending") ? "Pending" :
                            "NotSubmitted";

        return Ok(new { status = overallStatus, documents = docs });
    }

    [HttpPost("review/{documentId:guid}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> ReviewDocument(Guid documentId, [FromBody] ReviewDocumentRequest request)
    {
        var reviewerId = GetUserId();
        var command = new ReviewDocumentCommand(documentId, reviewerId, request.Approved, request.RejectionReason, request.Notes);
        var result = await _kycService.ReviewDocumentAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    [HttpGet("pending")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GetPendingReviews()
    {
        var result = await _kycService.GetPendingReviewsAsync();
        return Ok(result.Value ?? []);
    }

}

