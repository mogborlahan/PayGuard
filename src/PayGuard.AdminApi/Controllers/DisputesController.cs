using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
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
    private readonly EscrowService _escrowService;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ILogger<DisputesController> _logger;

    public DisputesController(
        DisputeService disputeService,
        EscrowService escrowService,
        UserManager<ApplicationUser> userManager,
        ILogger<DisputesController> logger)
    {
        _disputeService = disputeService;
        _escrowService = escrowService;
        _userManager = userManager;
        _logger = logger;
    }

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

            return Ok(result.Value);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to dismiss dispute {Id}", id);
            return BadRequest(new { message = $"Failed to dismiss dispute: {ex.Message}" });
        }
    }

    #region Enrichment

    private static readonly DisputeStatus[] AllStatuses =
        [DisputeStatus.Open, DisputeStatus.UnderReview, DisputeStatus.Resolved, DisputeStatus.Dismissed];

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
            txn, d.Evidence, messages);
    }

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
    IReadOnlyList<AdminDisputeMessageResult> Messages);
