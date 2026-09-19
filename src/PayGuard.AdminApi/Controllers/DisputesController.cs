using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayGuard.Admin.Application;
using PayGuard.Admin.Infrastructure;
using PayGuard.Dispute.Application;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Identity.Domain;
using PayGuard.Shared.DTOs;
using PayGuard.Shared.Enums;
using PayGuard.AdminApi.Authorization;

namespace PayGuard.AdminApi.Controllers;

/// <summary>
/// Admin dispute management — view and mediate disputes.
/// The detail view joins the dispute record with the escrow transaction and the
/// parties involved so the admin can actually see what was bought, for how much,
/// who is involved, what evidence was submitted, and the conversation thread —
/// then resolve, dismiss, escalate, or post a mediation message.
/// This controller serves the Admin SPA /disputes/* endpoints.
/// </summary>
[ApiController]
[Route("api/admin/[controller]")]
[Authorize(Policy = "AdminOnly")]
[EnableRateLimiting("Global")]
public class DisputesController : AdminBaseController
{
    private readonly DisputeService _disputeService;
    private readonly DisputeRepository _disputeRepository;
    private readonly EscrowService _escrowService;
    private readonly AdminService _adminService;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IConfiguration _configuration;
    private readonly HttpClient? _httpClient;
    private readonly ILogger<DisputesController> _logger;

    public DisputesController(
        DisputeService disputeService,
        DisputeRepository disputeRepository,
        EscrowService escrowService,
        AdminService adminService,
        UserManager<ApplicationUser> userManager,
        IConfiguration configuration,
        ILogger<DisputesController> logger,
        HttpClient? httpClient = null)
    {
        _disputeService = disputeService;
        _disputeRepository = disputeRepository;
        _escrowService = escrowService;
        _adminService = adminService;
        _userManager = userManager;
        _configuration = configuration;
        _httpClient = httpClient;
        _logger = logger;
    }

    /// <summary>
    /// Verifies the integrity of a submitted evidence file (G13, spec §18): re-downloads the
    /// stored object and compares its SHA-256 against the hash recorded at upload, and — once
    /// the dispute has been ruled — recomputes the merkle root over the current records and
    /// compares it with the root anchored at ruling time. The two checks are reported
    /// separately so an admin can tell a tampered file from an unreachable one.
    /// </summary>
    [HttpGet("disputes/{disputeId:guid}/evidence/{evidenceId:guid}/verify")]
    [Authorize(Policy = Permissions.DisputesView)]
    [ProducesResponseType(typeof(AdminEvidenceVerifyResult), 200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> VerifyEvidence(Guid disputeId, Guid evidenceId)
    {
        var dispute = await _disputeRepository.GetByIdAsync(disputeId);
        if (dispute is null)
            return NotFound(new { message = "Dispute not found" });

        var evidence = dispute.Evidence.FirstOrDefault(e => e.Id == evidenceId);
        if (evidence is null)
            return NotFound(new { message = "Evidence not found" });

        // 1) Record-anchor check: recompute the merkle root over the current evidence and
        //    messages and compare with the root anchored at ruling time. A match means every
        //    record the arbitrators saw (including this file's recorded hash) is unchanged.
        var anchored = !string.IsNullOrWhiteSpace(dispute.EvidenceMerkleRoot);
        string? recomputedRoot = null;
        var anchorOk = true;
        if (anchored)
        {
            recomputedRoot = DisputeResolutionService.ComputeEvidenceRoot(dispute,
                dispute.ResolutionBuyerBps ?? 0, dispute.ResolutionSellerBps ?? 0,
                dispute.Resolution ?? string.Empty);
            anchorOk = string.Equals(recomputedRoot, dispute.EvidenceMerkleRoot, StringComparison.OrdinalIgnoreCase);
        }

        // 2) Content check: re-download the stored object and re-hash it.
        string? computedHash = null;
        long? fetchedBytes = null;
        string? detail = null;
        var contentOk = false;
        if (string.IsNullOrWhiteSpace(evidence.FileUrl))
        {
            detail = "evidence record has no stored object URL";
        }
        else if (string.IsNullOrWhiteSpace(evidence.FileHash))
        {
            detail = "no content hash was recorded at upload";
        }
        else if (_httpClient is null)
        {
            detail = "verification client unavailable";
        }
        else
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                using var response = await _httpClient.GetAsync(evidence.FileUrl, cts.Token);
                if (response.IsSuccessStatusCode)
                {
                    var bytes = await response.Content.ReadAsByteArrayAsync(cts.Token);
                    fetchedBytes = bytes.LongLength;
                    computedHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
                    contentOk = string.Equals(computedHash, evidence.FileHash, StringComparison.OrdinalIgnoreCase);
                    if (!contentOk)
                        detail = "content hash does not match the hash recorded at upload";
                }
                else
                {
                    detail = $"stored object returned HTTP {(int)response.StatusCode}";
                }
            }
            catch (Exception ex)
            {
                detail = ex.Message;
            }
        }

        var verified = anchorOk && contentOk;
        return Ok(new AdminEvidenceVerifyResult(
            evidence.Id, disputeId, evidence.FileHash, computedHash, fetchedBytes,
            anchored, anchorOk, contentOk, verified, detail,
            anchored ? dispute.EvidenceMerkleRoot : null, recomputedRoot));
    }

    private static long ToMinorSafe(decimal amount)
    {
        try { return (long)(amount * 100); }
        catch (OverflowException) { return long.MaxValue; }
    }

    private decimal HighValueThreshold =>
        _configuration.GetValue<decimal?>("Disputes:HighValueThreshold") ?? 500_000m;

    /// <summary>
    /// All disputes, optionally filtered by status (comma-separated list of
    /// Open, UnderReview, Resolved, Dismissed — omit for everything). Each row is
    /// enriched with the escrow reference and the name of the party who opened it.
    /// </summary>
    [HttpGet]
    [Authorize(Policy = Permissions.DisputesView)]
    [ProducesResponseType(typeof(IReadOnlyList<AdminDisputeListItemResult>), 200)]
    public async Task<IActionResult> GetAll([FromQuery] string? status = null)
    {
        try
        {
            var statuses = ParseStatusFilter(status);
            var rows = await FetchByStatusesAsync(statuses);
            return Ok(await EnrichListAsync(rows));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to fetch disputes for admin");
            return Ok(Array.Empty<AdminDisputeListItemResult>());
        }
    }

    /// <summary>
    /// Open + UnderReview disputes for admin review (kept for dashboard/SPA
    /// compatibility — same enriched shape as GET /disputes).
    /// </summary>
    [HttpGet("pending")]
    [Authorize(Policy = Permissions.DisputesView)]
    [ProducesResponseType(typeof(IReadOnlyList<AdminDisputeListItemResult>), 200)]
    public async Task<IActionResult> GetPending()
    {
        try
        {
            var rows = await FetchByStatusesAsync([DisputeStatus.Open, DisputeStatus.UnderReview]);
            return Ok(await EnrichListAsync(rows));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to fetch pending disputes for admin");
            return Ok(Array.Empty<AdminDisputeListItemResult>());
        }
    }

    /// <summary>
    /// Full dispute record for mediation: dispute details + the escrow transaction
    /// context (reference, amount, item, parties) + evidence + the message thread.
    /// </summary>
    [HttpGet("{id:guid}")]
    [Authorize(Policy = Permissions.DisputesView)]
    [ProducesResponseType(typeof(AdminDisputeDetailResult), 200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> GetById(Guid id)
    {
        try
        {
            var result = await _disputeService.GetDisputeAsync(id);
            if (result.IsFailure || result.Value is null)
                return NotFound(new { message = "Dispute not found" });

            return Ok(await EnrichDetailAsync(result.Value));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to fetch dispute {Id}", id);
            return NotFound(new { message = "Dispute not found" });
        }
    }

    /// <summary>
    /// Posts a mediation message from the admin to the dispute thread. Both parties
    /// see it (marked "Admin") on their mobile/web dispute screens.
    /// </summary>
    [HttpPost("{id:guid}/messages")]
    [Authorize(Policy = Permissions.DisputesResolve)]
    [ProducesResponseType(typeof(DisputeMessageResult), 200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> AddMessage(Guid id, [FromBody] AddDisputeMessageRequest request)
    {
        try
        {
            var adminId = GetUserId();
            var result = await _disputeService.AddMessageAsync(
                new AddMessageCommand(id, adminId, request.Message, IsAdminMessage: true));

            if (result.IsFailure)
            {
                var dispute = await _disputeService.GetDisputeAsync(id);
                var statusCode = dispute.IsFailure ? 404 : 400;
                return statusCode == 404
                    ? NotFound(new { message = "Dispute not found" })
                    : BadRequest(new { message = result.Error ?? "Failed to post message" });
            }

            _logger.LogInformation("Admin {AdminId} posted a message on dispute {Id}", adminId, id);
            return Ok(result.Value);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to post admin message on dispute {Id}", id);
            return BadRequest(new { message = $"Failed to post message: {ex.Message}" });
        }
    }

    /// <summary>
    /// Admin escalates a dispute to a higher review level.
    /// </summary>
    [HttpPost("{id:guid}/escalate")]
    [Authorize(Policy = Permissions.DisputesEscalate)]
    [ProducesResponseType(typeof(DisputeResult), 200)]
    [ProducesResponseType(400)]
    public async Task<IActionResult> Escalate(Guid id, [FromBody] EscalateDisputeRequest request)
    {
        try
        {
            var adminId = GetUserId();
            var command = new EscalateDisputeCommand(id, adminId, request.Notes);
            var result = await _disputeService.EscalateDisputeAsync(command);

            if (result.IsFailure)
                return BadRequest(new { message = result.Error ?? "Failed to escalate dispute" });

            // Admin-audit row (§28 audit trail) — EntityId = dispute id so the
            // escalation toast's "View audit log" deep-link hits this entry.
            try
            {
                await _adminService.LogAdminActionAsync(new LogAdminActionCommand(
                    adminId, "EscalateDispute", "Dispute", id.ToString(),
                    request.Notes ?? "Escalated to the senior review tier"));
            }
            catch (Exception auditEx)
            {
                _logger.LogWarning(auditEx, "Failed to write audit row for dispute escalation {DisputeId} (non-critical)", id);
            }

            _logger.LogInformation("Admin {AdminId} escalated dispute {Id} with notes: {Notes}", adminId, id, request.Notes);
            return Ok(result.Value);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to escalate dispute {Id}", id);
            return BadRequest(new { message = $"Failed to escalate dispute: {ex.Message}" });
        }
    }

    /// <summary>
    /// Assigns a dispute to a specific admin for handling (spec §11.2). Mirrors the user-facing
    /// <see cref="DisputeService.AssignDisputeAsync"/> so the admin queue can be triaged by owner.
    /// </summary>
    // Assignment is a MUTATION: it changes who owns the dispute. It used to require only
    // DisputesView, which is held by read-only roles (Viewer) — a read permission must not
    // authorize a write.
    [HttpPost("{id:guid}/assign")]
    [Authorize(Policy = Permissions.DisputesResolve)]
    [ProducesResponseType(typeof(DisputeResult), 200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> Assign(Guid id, [FromBody] AssignDisputeRequest request)
    {
        try
        {
            var result = await _disputeService.AssignDisputeAsync(id, request.AdminId);
            if (result.IsFailure)
            {
                var dispute = await _disputeService.GetDisputeAsync(id);
                return dispute.IsFailure
                    ? NotFound(new { message = "Dispute not found" })
                    : BadRequest(new { message = result.Error ?? "Failed to assign dispute" });
            }

            _logger.LogInformation("Admin {Actor} assigned dispute {Id} to admin {Assignee}",
                GetUserId(), id, request.AdminId);
            return Ok(result.Value);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to assign dispute {Id}", id);
            return BadRequest(new { message = $"Failed to assign dispute: {ex.Message}" });
        }
    }

    /// <summary>
    /// Admin resolves a dispute with a decision, fault party, severity, and notes.
    /// </summary>
    [HttpPost("{id:guid}/resolve")]
    [Authorize(Policy = Permissions.DisputesResolve)]
    [ProducesResponseType(typeof(DisputeResult), 200)]
    [ProducesResponseType(400)]
    public async Task<IActionResult> Resolve(Guid id, [FromBody] ResolveDisputeRequest request)
    {
        try
        {
            var adminId = GetUserId();
            var command = new ResolveDisputeCommand(id, adminId, request.Resolution,
                request.Severity, request.FaultParty, request.AdminNotes);
            var result = await _disputeService.ResolveDisputeAsync(command);

            if (result.IsFailure)
                return BadRequest(new { message = result.Error ?? "Failed to resolve dispute" });

            return Ok(result.Value);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to resolve dispute {Id}", id);
            return BadRequest(new { message = $"Failed to resolve dispute: {ex.Message}" });
        }
    }

    /// <summary>
    /// Admin dismisses a dispute without assigning fault.
    /// </summary>
    [HttpPost("{id:guid}/dismiss")]
    [Authorize(Policy = Permissions.DisputesDismiss)]
    [ProducesResponseType(typeof(DisputeResult), 200)]
    [ProducesResponseType(400)]
    public async Task<IActionResult> Dismiss(Guid id, [FromBody] DismissDisputeRequest request)
    {
        try
        {
            var adminId = GetUserId();
            var command = new DismissDisputeCommand(id, adminId, request.Reason, request.AdminNotes);
            var result = await _disputeService.DismissDisputeAsync(command);

            if (result.IsFailure)
                return BadRequest(new { message = result.Error ?? "Failed to dismiss dispute" });

            // Admin-audit row (§28 audit trail) — EntityId = dispute id so the
            // dismissal toast's "View audit log" deep-link hits this entry.
            try
            {
                await _adminService.LogAdminActionAsync(new LogAdminActionCommand(
                    adminId, "DismissDispute", "Dispute", id.ToString(),
                    request.Reason ?? "Dismissed without assigning fault"));
            }
            catch (Exception auditEx)
            {
                _logger.LogWarning(auditEx, "Failed to write audit row for dispute dismissal {DisputeId} (non-critical)", id);
            }

            return Ok(result.Value);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to dismiss dispute {Id}", id);
            return BadRequest(new { message = $"Failed to dismiss dispute: {ex.Message}" });
        }
    }

    /// <summary>
    /// Returns the full chronological audit history for a dispute: evidence submissions,
    /// messages, and resolution proposals with their approvals. This is the admin-only
    /// tamper-evidence view (spec §11.3 audit), adapted to the split-module architecture.
    /// </summary>
    [HttpGet("{id:guid}/audit")]
    [Authorize(Policy = Permissions.AuditView)]
    [ProducesResponseType(typeof(IReadOnlyList<AuditTimelineEntry>), 200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> GetAuditHistory(Guid id)
    {
        var disputeResult = await _disputeService.GetDisputeAsync(id);
        if (disputeResult.IsFailure)
            return NotFound(new { message = "Dispute not found" });
        var dispute = disputeResult.Value!;

        var proposals = await _disputeRepository.GetProposalsByDisputeAsync(id);

        var timeline = new List<AuditTimelineEntry>();

        foreach (var e in dispute.Evidence.OrderBy(x => x.UploadedAt))
            timeline.Add(new AuditTimelineEntry(e.UploadedAt, "EvidenceSubmitted",
                $"Evidence {e.Id} uploaded by {e.UploadedBy}: {e.Description ?? "(no description)"}",
                e.Id, e.UploadedBy));

        foreach (var m in dispute.Messages.OrderBy(x => x.CreatedAt))
            timeline.Add(new AuditTimelineEntry(m.CreatedAt, "MessagePosted",
                $"Message from {(m.IsAdminMessage ? "admin" : "party")} {m.SenderId}: {Truncate(m.Message, 200)}",
                m.Id, m.SenderId));

        foreach (var p in proposals)
        {
            timeline.Add(new AuditTimelineEntry(p.CreatedAt, "ResolutionProposed",
                $"Resolution proposed by {p.ProposedByAdminId}: {p.BuyerBps}/{p.SellerBps} — {Truncate(p.Notes, 200)}",
                p.Id, p.ProposedByAdminId));

            foreach (var a in p.Approvals.OrderBy(x => x.CreatedAt))
                timeline.Add(new AuditTimelineEntry(a.CreatedAt, "ResolutionApproved",
                    $"Proposal {p.Id} approved by {a.AdminId}",
                    p.Id, a.AdminId));

            if (p.Executed)
                timeline.Add(new AuditTimelineEntry(p.CreatedAt.AddMilliseconds(1), "ResolutionExecuted",
                    $"Proposal {p.Id} executed (buyer {p.BuyerBps}bp / seller {p.SellerBps}bp)",
                    p.Id, p.ProposedByAdminId));

            if (p.Rejected && p.RejectedAt.HasValue)
                timeline.Add(new AuditTimelineEntry(p.RejectedAt.Value, "ResolutionRejected",
                    $"Proposal {p.Id} rejected",
                    p.Id, null));
        }

        timeline.Add(new AuditTimelineEntry(dispute.CreatedAt, "DisputeOpened",
            $"Dispute opened by {dispute.OpenedBy} on transaction {dispute.TransactionId}: {dispute.Reason}",
            dispute.Id, dispute.OpenedBy));

        if (dispute.ResolvedBy.HasValue && dispute.ResolvedAt.HasValue)
            timeline.Add(new AuditTimelineEntry(dispute.ResolvedAt.Value, "DisputeResolved",
                $"Dispute resolved: {dispute.Resolution ?? "(no notes)"}",
                dispute.Id, dispute.ResolvedBy));

        return Ok(timeline.OrderBy(t => t.Timestamp));
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : string.Concat(s.AsSpan(0, max), "...");

    /// <summary>A single entry in the dispute audit timeline.</summary>
    public record AuditTimelineEntry(
        DateTime Timestamp,
        string EventType,
        string Details,
        Guid? EntityId,
        Guid? ActorId);

    #region Enrichment

    private static readonly DisputeStatus[] AllStatuses =
    [
        DisputeStatus.Open, DisputeStatus.UnderReview, DisputeStatus.Resolved,
        DisputeStatus.Dismissed, DisputeStatus.Escalated, DisputeStatus.Finalized
    ];

    private static List<DisputeStatus> ParseStatusFilter(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
            return [.. AllStatuses];

        var parsed = status.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => Enum.TryParse<DisputeStatus>(s, true, out var value) ? value : (DisputeStatus?)null)
            .Where(v => v is not null)
            .Select(v => v!.Value)
            .ToList();

        return parsed.Count > 0 ? parsed : [.. AllStatuses];
    }

    private async Task<List<DisputeResult>> FetchByStatusesAsync(IReadOnlyList<DisputeStatus> statuses)
    {
        var all = new List<DisputeResult>();
        foreach (var status in statuses)
        {
            var result = await _disputeService.GetDisputesByStatusAsync(status);
            if (result.IsSuccess && result.Value is not null)
                all.AddRange(result.Value);
        }
        return all.OrderByDescending(d => d.CreatedAt).ToList();
    }

    private async Task<Dictionary<Guid, ApplicationUser>> GetUsersAsync(IEnumerable<Guid> ids)
    {
        var distinct = ids.Where(i => i != Guid.Empty).Distinct().ToList();
        if (distinct.Count == 0) return new Dictionary<Guid, ApplicationUser>();

        return await _userManager.Users
            .Where(u => distinct.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id);
    }

    private static string DisplayName(ApplicationUser? user, Guid fallbackId)
    {
        if (user is null) return fallbackId.ToString()[..8];
        var name = $"{user.FirstName} {user.LastName}".Trim();
        return string.IsNullOrWhiteSpace(name) ? user.Email ?? fallbackId.ToString()[..8] : name;
    }

    private async Task<List<AdminDisputeListItemResult>> EnrichListAsync(IReadOnlyList<DisputeResult> disputes)
    {
        if (disputes.Count == 0) return [];

        var users = await GetUsersAsync(disputes.Select(d => d.OpenedBy));
        var txnRefs = new Dictionary<Guid, string>();
        foreach (var txnId in disputes.Select(d => d.TransactionId).Distinct())
        {
            try
            {
                var txn = await _escrowService.GetTransactionAsync(txnId);
                txnRefs[txnId] = txn.IsSuccess && txn.Value is not null ? txn.Value.Reference : txnId.ToString()[..8];
            }
            catch
            {
                txnRefs[txnId] = txnId.ToString()[..8];
            }
        }

        return disputes.Select(d => new AdminDisputeListItemResult(
            d.Id, d.TransactionId,
            txnRefs.GetValueOrDefault(d.TransactionId) ?? d.TransactionId.ToString()[..8],
            d.Status, d.Reason,
            d.OpenedBy,
            DisplayName(users.GetValueOrDefault(d.OpenedBy), d.OpenedBy),
            users.GetValueOrDefault(d.OpenedBy)?.Email,
            d.CreatedAt, d.ResolvedAt, d.Resolution, d.Severity, d.FaultParty)).ToList();
    }

    private async Task<AdminDisputeDetailResult> EnrichDetailAsync(DisputeResult d)
    {
        // Collect every user id referenced by the dispute: opener, resolver, message senders, parties.
        var ids = new List<Guid> { d.OpenedBy };
        if (d.ResolvedBy is not null) ids.Add(d.ResolvedBy.Value);
        ids.AddRange(d.Messages.Select(m => m.SenderId));

        // Transaction context is best-effort — a missing txn must not fail the detail view.
        TransactionDetailResult? txnRaw = null;
        try
        {
            var txnResult = await _escrowService.GetTransactionAsync(d.TransactionId);
            if (txnResult.IsSuccess && txnResult.Value is not null)
            {
                txnRaw = txnResult.Value;
                ids.Add(txnRaw.BuyerId);
                ids.Add(txnRaw.SellerId);
            }
        }
        catch { /* keep txn null */ }

        var users = await GetUsersAsync(ids);

        AdminTransactionContextResult? txn = null;
        if (txnRaw is not null)
        {
            var buyer = users.GetValueOrDefault(txnRaw.BuyerId);
            var seller = users.GetValueOrDefault(txnRaw.SellerId);
            txn = new AdminTransactionContextResult(
                txnRaw.Id, txnRaw.Reference, txnRaw.Status, txnRaw.DisplayStatus, txnRaw.Amount, txnRaw.Currency,
                txnRaw.Description, txnRaw.EscrowAmount, txnRaw.DeliveryFee,
                txnRaw.BuyerId, DisplayName(buyer, txnRaw.BuyerId), buyer?.Email,
                txnRaw.SellerId, DisplayName(seller, txnRaw.SellerId), seller?.Email,
                txnRaw.CreatedAt, txnRaw.FundedAt, txnRaw.DeliveredAt);
        }

        var messages = d.Messages.Select(m => new AdminDisputeMessageResult(
            m.Id, m.SenderId,
            m.IsAdminMessage ? "PayGuard Admin" : DisplayName(users.GetValueOrDefault(m.SenderId), m.SenderId),
            m.IsAdminMessage, m.Message, m.CreatedAt)).ToList();

        var riskFlags = await ComputeRiskFlagsAsync(d, txnRaw, users);
        var pendingRuling = await _disputeRepository.GetPendingProposalAsync(d.Id);
        AdminPendingRulingResult? pendingRulingView = null;
        if (pendingRuling is not null)
        {
            var proposer = users.GetValueOrDefault(pendingRuling.ProposedByAdminId);
            // Quorum is escalated→3, high-value (≥ DisputeResolutionService.HighValueThresholdMinor)→3, else 2.
            var txnMinor = txnRaw is null ? 0L : ToMinorSafe(txnRaw.Amount);
            var required = DisputeResolutionService.QuorumFor(txnMinor, d.Escalated);
            pendingRulingView = new AdminPendingRulingResult(
                pendingRuling.Id, pendingRuling.DisputeId, pendingRuling.ProposedByAdminId,
                pendingRuling.ProposedByAdminId == GetUserId(),
                RulingsController.ResolutionTypeLabel(pendingRuling.BuyerBps, pendingRuling.SellerBps),
                pendingRuling.BuyerBps, pendingRuling.SellerBps, pendingRuling.Notes,
                pendingRuling.Severity.ToString(), pendingRuling.FaultParty.ToString(),
                null, pendingRuling.Notes, pendingRuling.CreatedAt, pendingRuling.Approvals.Count,
                required);
        }

        return new AdminDisputeDetailResult(
            d.Id, d.TransactionId, txn?.Reference ?? d.TransactionId.ToString()[..8],
            d.Status, d.Reason,
            d.OpenedBy,
            DisplayName(users.GetValueOrDefault(d.OpenedBy), d.OpenedBy),
            users.GetValueOrDefault(d.OpenedBy)?.Email,
            d.CreatedAt,
            d.ResolvedBy,
            d.ResolvedBy is not null ? DisplayName(users.GetValueOrDefault(d.ResolvedBy.Value), d.ResolvedBy.Value) : null,
            d.ResolvedAt, d.Resolution, d.AdminNotes, d.Severity, d.FaultParty,
            txn, d.Evidence, messages,
            riskFlags, pendingRulingView,
            d.EvidenceDeadline, d.SlaDeadline, d.AssignedAdminId, d.Escalated, d.Appealed,
            d.ResolutionType, d.ResolutionBuyerBps, d.ResolutionSellerBps, d.EvidenceMerkleRoot);
    }

    /// <summary>
    /// Data-driven risk signals for the mediation workspace (the anti-fraud signals
    /// from the arbitration design, computed against live transaction/user data):
    /// serial disputants, disputes raised suspiciously close to delivery, new-account
    /// + high-value first disputes, and dispute-heavy trading pairs.
    /// </summary>
    private async Task<IReadOnlyList<string>> ComputeRiskFlagsAsync(
        DisputeResult d, TransactionDetailResult? txnRaw, IReadOnlyDictionary<Guid, ApplicationUser> users)
    {
        var flags = new List<string>();

        // Serial disputant: the opener has raised other disputes.
        try
        {
            var opened = await _disputeService.GetDisputesByUserAsync(d.OpenedBy);
            var otherDisputes = opened.IsSuccess && opened.Value is not null
                ? opened.Value.Count(x => x.Id != d.Id) : 0;
            if (otherDisputes >= 2)
                flags.Add($"Repeat disputant — opened {otherDisputes} other dispute(s)");
        }
        catch { /* best-effort */ }

        // Dispute raised suspiciously close to the delivery confirmation.
        if (txnRaw?.DeliveredAt is not null)
        {
            var raisedAfterDelivery = d.CreatedAt - txnRaw.DeliveredAt.Value;
            if (raisedAfterDelivery >= TimeSpan.Zero && raisedAfterDelivery <= TimeSpan.FromHours(72))
                flags.Add($"Raised only {Math.Max(1, (int)raisedAfterDelivery.TotalHours)}h after delivery confirmation");
        }

        // New account + high-value escrow (classic first-transaction fraud pattern).
        var opener = users.GetValueOrDefault(d.OpenedBy);
        if (opener?.CreatedAt is not null && txnRaw is not null)
        {
            var accountAge = DateTime.UtcNow - opener.CreatedAt;
            var escrowValue = txnRaw.EscrowAmount > 0 ? txnRaw.EscrowAmount : txnRaw.Amount;
            if (accountAge < TimeSpan.FromDays(30) && escrowValue >= HighValueThreshold)
                flags.Add($"New account ({accountAge.Days}d old) disputing a high-value escrow ({money(escrowValue)})");
        }

        return flags;
    }

    private static string money(decimal n) => n.ToString("N0");

    #endregion
}

/// <summary>Row in the admin dispute list — dispute + escrow reference + opener name.</summary>
public record AdminDisputeListItemResult(
    Guid Id,
    Guid TransactionId,
    string TransactionReference,
    string Status,
    string Reason,
    Guid OpenedBy,
    string? OpenedByName,
    string? OpenedByEmail,
    DateTime CreatedAt,
    DateTime? ResolvedAt,
    string? Resolution,
    string? Severity,
    string? FaultParty);

/// <summary>A message in a dispute thread with the sender resolved to a display name.</summary>
public record AdminDisputeMessageResult(
    Guid Id,
    Guid SenderId,
    string? SenderName,
    bool IsAdminMessage,
    string Message,
    DateTime CreatedAt);

/// <summary>Compact escrow context for a dispute so the admin can see what is in question.</summary>
public record AdminTransactionContextResult(
    Guid Id,
    string Reference,
    string Status,
    string DisplayStatus,
    decimal Amount,
    string Currency,
    string Description,
    decimal EscrowAmount,
    decimal DeliveryFee,
    Guid BuyerId,
    string? BuyerName,
    string? BuyerEmail,
    Guid SellerId,
    string? SellerName,
    string? SellerEmail,
    DateTime CreatedAt,
    DateTime? FundedAt,
    DateTime? DeliveredAt);

/// <summary>Outcome of an evidence integrity verification (G13).</summary>
public record AdminEvidenceVerifyResult(
    Guid EvidenceId,
    Guid DisputeId,
    string? RecordedHash,
    string? ComputedHash,
    long? FetchedBytes,
    bool Anchored,
    bool AnchorOk,
    bool ContentOk,
    bool Verified,
    string? Detail,
    string? StoredRoot,
    string? RecomputedRoot);

/// <summary>Full dispute detail for the admin mediation workspace.</summary>
public record AdminDisputeDetailResult(
    Guid Id,
    Guid TransactionId,
    string TransactionReference,
    string Status,
    string Reason,
    Guid OpenedBy,
    string? OpenedByName,
    string? OpenedByEmail,
    DateTime CreatedAt,
    Guid? ResolvedBy,
    string? ResolvedByName,
    DateTime? ResolvedAt,
    string? Resolution,
    string? AdminNotes,
    string? Severity,
    string? FaultParty,
    AdminTransactionContextResult? Transaction,
    IReadOnlyList<DisputeEvidenceResult> Evidence,
    IReadOnlyList<AdminDisputeMessageResult> Messages,
    IReadOnlyList<string>? RiskFlags = null,
    AdminPendingRulingResult? PendingRuling = null,
    DateTime? EvidenceDeadline = null,
    DateTime? SlaDeadline = null,
    Guid? AssignedAdminId = null,
    bool Escalated = false,
    bool Appealed = false,
    string? ResolutionType = null,
    int? ResolutionBuyerBps = null,
    int? ResolutionSellerBps = null,
    string? EvidenceMerkleRoot = null);
