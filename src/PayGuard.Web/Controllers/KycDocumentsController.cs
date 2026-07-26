using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Identity.Domain;
using PayGuard.KYC.Application;
using PayGuard.KYC.Infrastructure;
using PayGuard.Shared.Enums;
using PayGuard.Shared.DTOs;
using PayGuard.Web.DTOs;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Handles KYC document file uploads to MinIO object storage and then
/// submits the resulting file URL to the KYC service for verification.
/// </summary>
[ApiController]
[Route("api/kyc/documents")]
[Authorize]
[EnableRateLimiting("Global")]
public class KycDocumentsController : BaseController
{
    private readonly KYCService _kycService;
    private readonly MinioObjectStorageService _storageService;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IConfiguration _configuration;
    private static readonly string[] AllowedContentTypes = ["image/jpeg", "image/png", "image/webp", "application/pdf"];
    private const long MaxFileSize = 10 * 1024 * 1024; // 10 MB

    public KycDocumentsController(
        KYCService kycService,
        MinioObjectStorageService storageService,
        UserManager<ApplicationUser> userManager,
        IConfiguration configuration)
    {
        _kycService = kycService;
        _storageService = storageService;
        _userManager = userManager;
        _configuration = configuration;
    }

    /// <summary>
    /// Upload a KYC document. Accepts multipart form data with the file and document type.
    /// The file is stored in MinIO's KYC bucket, then a KYC document record is created.
    /// </summary>
    [HttpPost("upload")]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(KycDocumentResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> UploadDocument(
        [FromForm] UploadKycDocumentRequest request)
    {
        if (request.File is null || request.File.Length == 0)
            return BadRequest(new ErrorResponse("File is required", 400));

        if (request.File.Length > MaxFileSize)
            return BadRequest(new ErrorResponse($"File size must be less than {MaxFileSize / (1024 * 1024)} MB", 400));

        if (!AllowedContentTypes.Contains(request.File.ContentType))
            return BadRequest(new ErrorResponse(
                $"Invalid file type. Allowed: {string.Join(", ", AllowedContentTypes)}", 400));

        var userId = GetUserId();

        // Only sellers can upload KYC documents (BusinessRegistration) — 
        // buyers auto-verify NIN, BVN, face, phone, and email through the system.
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is not null)
        {
            var roles = await _userManager.GetRolesAsync(user);
            bool isSeller = roles.Any(r => r.Equals("Seller", StringComparison.OrdinalIgnoreCase));
            if (!isSeller)
                return BadRequest(new ErrorResponse(
                    "Only sellers can upload business verification documents. Buyers complete verification through NIN, BVN, and face/liveness checks.", 400));
        }


        try
        {
            // Upload to MinIO
            var bucket = _configuration["MinIO:Buckets:KycDocuments"] ?? "payguard-kyc-dev";
            var objectName = $"users/{userId:N}/{Guid.NewGuid():N}_{request.File.FileName}";

            await using var stream = request.File.OpenReadStream();
            var fileUrl = await _storageService.UploadAsync(bucket, objectName, stream, request.File.ContentType);

            // Submit to KYC service
            var command = new SubmitDocumentCommand(userId, request.DocumentType, fileUrl);
            var result = await _kycService.SubmitDocumentAsync(command);

            if (result.IsFailure)
                return BadRequest(new ErrorResponse(result.Error!, 400));

            return Ok(result.Value);
        }
        catch (Exception ex)
        {
            return StatusCode(500, new ErrorResponse($"Upload failed: {ex.Message}", 500));
        }
    }

    /// <summary>
    /// Resubmit a previously rejected or expired KYC document with a new file.
    /// Accepts multipart form data. The original document is preserved for audit trail.
    /// Route includes "upload" to distinguish from KYCController's JSON-only resubmit.
    /// </summary>
    [HttpPost("{documentId:guid}/resubmit-file")]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(KycDocumentResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ResubmitDocumentWithFile(
        Guid documentId,
        [FromForm] UploadKycDocumentRequest request)
    {
        if (request.File is null || request.File.Length == 0)
            return BadRequest(new ErrorResponse("File is required", 400));

        if (request.File.Length > MaxFileSize)
            return BadRequest(new ErrorResponse($"File size must be less than {MaxFileSize / (1024 * 1024)} MB", 400));

        if (!AllowedContentTypes.Contains(request.File.ContentType))
            return BadRequest(new ErrorResponse(
                $"Invalid file type. Allowed: {string.Join(", ", AllowedContentTypes)}", 400));

        var userId = GetUserId();

        // Only sellers can resubmit KYC documents — 
        // buyers auto-verify through NIN, BVN, face, phone, and email.
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is not null)
        {
            var roles = await _userManager.GetRolesAsync(user);
            bool isSeller = roles.Any(r => r.Equals("Seller", StringComparison.OrdinalIgnoreCase));
            if (!isSeller)
                return BadRequest(new ErrorResponse(
                    "Only sellers can resubmit business verification documents.", 400));
        }


        try
        {
            // Upload to MinIO
            var bucket = _configuration["MinIO:Buckets:KycDocuments"] ?? "payguard-kyc-dev";
            var objectName = $"users/{userId:N}/{Guid.NewGuid():N}_{request.File.FileName}";

            await using var stream = request.File.OpenReadStream();
            var fileUrl = await _storageService.UploadAsync(bucket, objectName, stream, request.File.ContentType);

            // Resubmit via KYC service
            var command = new ResubmitDocumentCommand(userId, documentId, request.DocumentType, fileUrl);
            var result = await _kycService.ResubmitDocumentAsync(command);

            if (result.IsFailure)
                return BadRequest(new ErrorResponse(result.Error!, 400));

            // Reset user's KYC status back to Pending since they've resubmitted
            // user variable already declared above for the seller role check
            if (user is not null && user.KYCStatus != KYCStatus.Pending)
            {
                user.KYCStatus = KYCStatus.Pending;
                await _userManager.UpdateAsync(user);

            }

            return Ok(result.Value);
        }
        catch (Exception ex)
        {
            return StatusCode(500, new ErrorResponse($"Upload failed: {ex.Message}", 500));
        }
    }
}
