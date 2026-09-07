using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PayGuard.Dispute.Application;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Identity.Domain;
using PayGuard.KYC.Infrastructure;
using PayGuard.Shared.Enums;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.DTOs;
using PayGuard.Web.DTOs;
using PayGuard.Web.Middleware;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Manages the dispute resolution lifecycle: opening disputes, adding evidence,
/// escalating, resolving, and dismissing disputes.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
[EnableRateLimiting("Global")]
public class DisputeController : BaseController
{
    private readonly DisputeService _disputeService;
    private readonly EscrowService _escrowService;
    private readonly MinioObjectStorageService _storageService;
    private readonly IFileScanner _fileScanner;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IConfiguration _configuration;
    private readonly ILogger<DisputeController> _logger;
    private static readonly string[] AllowedContentTypes = ["image/jpeg", "image/png", "image/webp", "application/pdf", "text/plain"];
    // Spec §11.7: 25 MB evidence cap (ClamAV gate + MIME allowlist enforced below).
    private const long MaxFileSize = 25 * 1024 * 1024; // 25 MB

    public DisputeController(
        DisputeService disputeService,
        EscrowService escrowService,
        MinioObjectStorageService storageService,
        IFileScanner fileScanner,
        UserManager<ApplicationUser> userManager,
        IConfiguration configuration,
        ILogger<DisputeController> logger)
    {
        _disputeService = disputeService;
        _escrowService = escrowService;
        _storageService = storageService;
        _fileScanner = fileScanner;
        _userManager = userManager;
        _configuration = configuration;
        _logger = logger;
    }

    [HttpPost("{transactionId:guid}")]
    [EnableRateLimiting("DisputeOpen")]
    [RequireStepUp(ActionType = "open_dispute")]
    [ProducesResponseType(typeof(DisputeResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> Open(Guid transactionId, [FromBody] OpenDisputeRequest request)
    {
        var userId = GetUserId();
        var command = new OpenDisputeCommand(transactionId, userId, request.Reason);
        var result = await _disputeService.OpenDisputeAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        // Keep the escrow transaction in sync: a dispute record without a Disputed
        // transaction leaves the seller's dashboard stuck on Delivered/Release.
        // Best-effort — the record is authoritative for the dispute lifecycle.
        try
        {
            var flip = await _escrowService.DisputeTransactionAsync(
                new DisputeTransactionCommand(transactionId, userId, result.Value!.Id));
            if (flip.IsFailure)
                _logger.LogWarning(
                    "Dispute {DisputeId} opened but transaction {TxnId} not flipped: {Error}",
                    result.Value.Id, transactionId, flip.Error);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to flip transaction {TxnId} after opening dispute", transactionId);
        }

        // Place the dispute bond (spec §5/§9/§14): the amount is computed server-side from the
        // deal value and the disputant's risk profile, then enqueued through the payment outbox
        // (BondHold op). Best-effort — the dispute record is authoritative; a failed bond enqueue
        // never blocks the dispute and is surfaced as an anomaly for ops review.
        try
        {
            var profile = await GetDisputantProfileAsync(userId);
            var bond = await _escrowService.PlaceDisputeBondAsync(
                transactionId, result.Value!.Id, userId,
                profile.ReputationScore, profile.CompletedDeals, profile.DisputesRaisedLast30Days);
            if (bond.IsFailure)
                _logger.LogWarning(
                    "Bond hold not enqueued for dispute {DisputeId}: {Error}",
                    result.Value!.Id, bond.Error);
            else if (bond.Value > 0)
                _logger.LogInformation(
                    "Bond hold of {Amount} kobo enqueued for dispute {DisputeId}",
                    bond.Value, result.Value.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to enqueue bond hold for dispute {DisputeId}", result.Value!.Id);
        }

        return Ok(result.Value);
    }

    /// <summary>
    /// Risk profile of the disputant used by the bond formula (spec §5): reputation score on the
    /// spec's 0..500 scale (TrustScore is stored 0..100, so it is scaled ×5), completed deals, and
    /// disputes raised in the last 30 days. Each lookup is best-effort — a lookup failure falls
    /// back to a neutral baseline instead of failing the dispute.
    /// </summary>
    private async Task<(int ReputationScore, int CompletedDeals, int DisputesRaisedLast30Days)> GetDisputantProfileAsync(Guid userId)
    {
        var reputationScore = 500; // neutral baseline
        try
        {
            var user = await _userManager.FindByIdAsync(userId.ToString());
            if (user is { TrustScore: > 0 })
                reputationScore = (int)Math.Clamp(user.TrustScore * 5m, 0m, 500m);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read trust score for user {UserId}", userId);
        }

        var completedDeals = 0;
        try
        {
            var txns = await _escrowService.GetUserTransactionsAsync(userId);
            if (txns.IsSuccess && txns.Value is not null)
                completedDeals = txns.Value.Count(t =>
                    t.Status is "Released" or "PayoutInitiated" or "PayoutSettled");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not count completed deals for user {UserId}", userId);
        }

        var disputes30d = 0;
        try
        {
            var disputes = await _disputeService.GetDisputesByUserAsync(userId);
            if (disputes.IsSuccess && disputes.Value is not null)
                disputes30d = disputes.Value.Count(d => d.CreatedAt >= DateTime.UtcNow.AddDays(-30));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not count recent disputes for user {UserId}", userId);
        }

        return (reputationScore, completedDeals, disputes30d);
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<DisputeResult>), 200)]
    public async Task<IActionResult> List()
    {
        var userId = GetUserId();
        try
        {
            // Disputes I opened, plus disputes on transactions I'm a party to
            // (a seller must see a buyer-opened dispute on their escrow).
            var opened = await _disputeService.GetDisputesByUserAsync(userId);
            var txns = await _escrowService.GetUserTransactionsAsync(userId);
            var txnIds = txns.IsSuccess && txns.Value is not null
                ? txns.Value.Select(t => t.Id).ToList()
                : [];
            var onMyTxns = await _disputeService.GetDisputesByTransactionsAsync(txnIds);

            var merged = new List<DisputeResult>();
            if (opened.IsSuccess && opened.Value is not null) merged.AddRange(opened.Value);
            if (onMyTxns.IsSuccess && onMyTxns.Value is not null) merged.AddRange(onMyTxns.Value);

            var distinct = merged
                .GroupBy(d => d.Id)
                .Select(g => g.First())
                .OrderByDescending(d => d.CreatedAt)
                .ToList();
            return Ok(distinct);
        }
        catch (Exception)
        {
            return Ok(Array.Empty<DisputeResult>());
        }
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(DisputeResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> GetById(Guid id)
    {
        var userId = GetUserId();
        var result = await _disputeService.GetDisputeAsync(id);

        if (result.IsFailure)
            return NotFound(new ErrorResponse(result.Error!, 404));

        if (!await CanAccessTransactionAsync(userId, result.Value!.TransactionId))
            return Forbid();

        return Ok(result.Value);
    }

    [HttpPost("{id:guid}/evidence")]
    [ProducesResponseType(typeof(DisputeEvidenceResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> AddEvidence(Guid id, [FromBody] AddEvidenceRequest request)
    {
        var userId = GetUserId();
        var dispute = await _disputeService.GetDisputeAsync(id);
        if (dispute.IsFailure)
            return NotFound(new ErrorResponse(dispute.Error!, 404));

        if (!await CanAccessTransactionAsync(userId, dispute.Value!.TransactionId))
            return Forbid();

        var command = new AddEvidenceCommand(id, userId, request.FileUrl, request.Description, request.FileHash);
        var result = await _disputeService.AddEvidenceAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    /// <summary>
    /// Upload a dispute evidence file to MinIO and attach it to the dispute.
    /// Accepts multipart form data with the file and an optional description.
    /// </summary>
    [HttpPost("{id:guid}/evidence/upload")]
    [EnableRateLimiting("EvidenceUpload")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxFileSize)]
    [ProducesResponseType(typeof(DisputeEvidenceResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> UploadEvidence(Guid id, [FromForm] UploadDisputeEvidenceRequest request)
    {
        if (request.File is null || request.File.Length == 0)
            return BadRequest(new ErrorResponse("File is required", 400));

        if (request.File.Length > MaxFileSize)
            return BadRequest(new ErrorResponse($"File size must be less than {MaxFileSize / (1024 * 1024)} MB", 400));

        if (!AllowedContentTypes.Contains(request.File.ContentType))
            return BadRequest(new ErrorResponse(
                $"Invalid file type. Allowed: {string.Join(", ", AllowedContentTypes)}", 400));

        var userId = GetUserId();

        // Verify the dispute exists and user has access
        var dispute = await _disputeService.GetDisputeAsync(id);
        if (dispute.IsFailure)
            return NotFound(new ErrorResponse(dispute.Error!, 404));

        if (!await CanAccessTransactionAsync(userId, dispute.Value!.TransactionId))
            return Forbid();

        try
        {
            // Upload to MinIO dispute-evidence bucket
            var bucket = _configuration["MinIO:Buckets:DisputeEvidence"] ?? "payguard-evidence-dev";

            // Buffer the content once and reuse it for the malware scan, the SHA-256
            // fingerprint and the object upload.
            await using var source = request.File.OpenReadStream();
            using var content = new MemoryStream();
            await source.CopyToAsync(content);
            content.Position = 0;

            // Malware gate (spec §11.7) — runs before the bytes are stored anywhere.
            var scan = await _fileScanner.ScanAsync(content, request.File.FileName);
            if (!scan.Clean)
            {
                _logger.LogWarning("Evidence upload rejected for dispute {DisputeId}: {Threat}", id, scan.ThreatName ?? scan.Detail);
                return BadRequest(new ErrorResponse(
                    $"File rejected by the malware scanner: {scan.ThreatName ?? scan.Detail}", 400));
            }

            // Compute the SHA-256 of the content at upload time — the immutable fingerprint
            // that later feeds the evidence merkle root anchored at ruling time.
            content.Position = 0;
            string fileHash;
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                fileHash = Convert.ToHexString(sha.ComputeHash(content)).ToLowerInvariant();
            }

            // Content-addressed key: hash-first prevents collisions and enables dedup (§15)
            var objectName = $"disputes/{id:N}/{fileHash}_{request.File.FileName}";

            content.Position = 0;
            var fileUrl = await _storageService.UploadAsync(bucket, objectName, content, request.File.ContentType);

            // Create the evidence record
            var command = new AddEvidenceCommand(id, userId, fileUrl, request.Description, fileHash);
            var result = await _disputeService.AddEvidenceAsync(command);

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
    /// List all evidence submitted on a dispute, oldest first.
    /// </summary>
    [HttpGet("{id:guid}/evidence")]
    [ProducesResponseType(typeof(IReadOnlyList<DisputeEvidenceResult>), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> GetEvidence(Guid id)
    {
        var userId = GetUserId();
        var dispute = await _disputeService.GetDisputeAsync(id);
        if (dispute.IsFailure)
            return NotFound(new ErrorResponse(dispute.Error!, 404));
        if (!await CanAccessTransactionAsync(userId, dispute.Value!.TransactionId))
            return Forbid();

        var result = await _disputeService.GetEvidenceAsync(id);
        return Ok(result.Value ?? []);
    }

    /// <summary>
    /// Get a single evidence item by id.
    /// </summary>
    [HttpGet("{id:guid}/evidence/{evidenceId:guid}")]
    [ProducesResponseType(typeof(DisputeEvidenceResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> GetEvidenceById(Guid id, Guid evidenceId)
    {
        var userId = GetUserId();
        var dispute = await _disputeService.GetDisputeAsync(id);
        if (dispute.IsFailure)
            return NotFound(new ErrorResponse(dispute.Error!, 404));
        if (!await CanAccessTransactionAsync(userId, dispute.Value!.TransactionId))
            return Forbid();

        var result = await _disputeService.GetEvidenceByIdAsync(id, evidenceId);
        if (result.IsFailure)
            return NotFound(new ErrorResponse(result.Error!, 404));
        return Ok(result.Value);
    }

    [HttpGet("transaction/{transactionId:guid}")]
    [ProducesResponseType(typeof(IReadOnlyList<DisputeResult>), 200)]
    public async Task<IActionResult> GetByTransaction(Guid transactionId)
    {
        var userId = GetUserId();
        if (!await CanAccessTransactionAsync(userId, transactionId))
            return Forbid();

        var result = await _disputeService.GetDisputesByTransactionAsync(transactionId);
        return Ok(result.Value ?? []);
    }

    [HttpPost("{id:guid}/resolve")]
    [Authorize(Policy = "AdminDispute")]
    [ProducesResponseType(typeof(DisputeResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> Resolve(Guid id, [FromBody] ResolveDisputeRequest request)
    {
        var adminId = GetUserId();
        var command = new ResolveDisputeCommand(id, adminId, request.Resolution,
            request.Severity, request.FaultParty, request.AdminNotes,
            request.ResolutionType, request.BuyerBps, request.SellerBps);
        var result = await _disputeService.ResolveDisputeAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    [HttpPost("{id:guid}/appeal")]
    [ProducesResponseType(typeof(DisputeResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> Appeal(Guid id, [FromBody] AppealDisputeRequest? request = null)
    {
        var userId = GetUserId();

        var dispute = await _disputeService.GetDisputeAsync(id);
        if (dispute.IsFailure)
            return NotFound(new ErrorResponse(dispute.Error!, 404));

        if (!await CanAccessTransactionAsync(userId, dispute.Value!.TransactionId))
            return Forbid();

        var result = await _disputeService.AppealDisputeAsync(id, userId, request?.Notes);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    [HttpPost("{id:guid}/dismiss")]
    [Authorize(Policy = "AdminDispute")]
    [ProducesResponseType(typeof(DisputeResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> Dismiss(Guid id, [FromBody] DismissDisputeRequest request)
    {
        var adminId = GetUserId();
        var command = new DismissDisputeCommand(id, adminId, request.Reason, request.AdminNotes);
        var result = await _disputeService.DismissDisputeAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    #region Dispute Messages

    /// <summary>
    /// Add a message to a dispute thread.
    /// Available to dispute participants (buyer/seller) and admins.
    /// </summary>
    [HttpPost("{id:guid}/messages")]
    [EnableRateLimiting("ChatMessage")]
    [ProducesResponseType(typeof(DisputeMessageResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> AddMessage(Guid id, [FromBody] AddDisputeMessageRequest request)
    {
        var userId = GetUserId();

        var dispute = await _disputeService.GetDisputeAsync(id);
        if (dispute.IsFailure)
            return NotFound(new ErrorResponse(dispute.Error!, 404));

        if (!await CanAccessTransactionAsync(userId, dispute.Value!.TransactionId))
            return Forbid();

        var command = new AddMessageCommand(id, userId, request.Message);
        var result = await _disputeService.AddMessageAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    /// <summary>
    /// Get all messages in a dispute thread, ordered chronologically.
    /// Available to dispute participants and admins.
    /// </summary>
    [HttpGet("{id:guid}/messages")]
    [ProducesResponseType(typeof(IReadOnlyList<DisputeMessageResult>), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> GetMessages(Guid id,
        [FromQuery] DateTimeOffset? before = null, [FromQuery] int? limit = 50)
    {
        var userId = GetUserId();

        var dispute = await _disputeService.GetDisputeAsync(id);
        if (dispute.IsFailure)
            return NotFound(new ErrorResponse(dispute.Error!, 404));

        if (!await CanAccessTransactionAsync(userId, dispute.Value!.TransactionId))
            return Forbid();

        var result = await _disputeService.GetMessagesAsync(id, before, limit);
        return Ok(result.Value ?? []);
    }

    #endregion

    [HttpGet("pending")]
    [Authorize(Policy = "AdminDispute")]
    [ProducesResponseType(typeof(IReadOnlyList<DisputeResult>), 200)]
    public async Task<IActionResult> GetPending()
    {
        var open = await _disputeService.GetDisputesByStatusAsync(DisputeStatus.Open);
        var underReview = await _disputeService.GetDisputesByStatusAsync(DisputeStatus.UnderReview);

        var all = new List<DisputeResult>();
        if (open.IsSuccess && open.Value is not null) all.AddRange(open.Value);
        if (underReview.IsSuccess && underReview.Value is not null) all.AddRange(underReview.Value);

        return Ok(all.OrderByDescending(d => d.CreatedAt).ToList());
    }

    private async Task<bool> CanAccessTransactionAsync(Guid userId, Guid transactionId)
    {
        try
        {
            var transaction = await _escrowService.GetTransactionAsync(transactionId);
            if (transaction.IsFailure || transaction.Value is null)
                return false;

            return transaction.Value.BuyerId == userId || transaction.Value.SellerId == userId;
        }
        catch (Exception)
        {
            return false;
        }
    }

}

