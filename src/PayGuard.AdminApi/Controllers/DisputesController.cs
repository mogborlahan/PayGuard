using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Dispute.Application;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Shared.DTOs;
using PayGuard.Shared.Enums;
using PayGuard.AdminApi.Authorization;

namespace PayGuard.AdminApi.Controllers;

/// <summary>
/// Admin dispute management — view pending disputes, resolve/dismiss.
/// This controller serves the Admin SPA /disputes/* endpoints.
/// </summary>
[ApiController]
[Route("api/admin/[controller]")]
[Authorize(Policy = "AdminOnly")]
[EnableRateLimiting("Global")]
public class DisputesController : AdminBaseController
{
    private readonly DisputeService _disputeService;
    private readonly ILogger<DisputesController> _logger;

    public DisputesController(DisputeService disputeService, ILogger<DisputesController> logger)
    {
        _disputeService = disputeService;
        _logger = logger;
    }

    /// <summary>
    /// Returns all pending disputes (Open + UnderReview) for admin review.
    /// Used by the Admin SPA dispute dashboard.
    /// </summary>
    [HttpGet("pending")]
    [Authorize(Policy = Permissions.DisputesView)]
    [ProducesResponseType(typeof(IReadOnlyList<DisputeResult>), 200)]
    public async Task<IActionResult> GetPending()
    {
        try
        {
            var open = await _disputeService.GetDisputesByStatusAsync(DisputeStatus.Open);
            var underReview = await _disputeService.GetDisputesByStatusAsync(DisputeStatus.UnderReview);

            var all = new List<DisputeResult>();
            if (open.IsSuccess && open.Value is not null) all.AddRange(open.Value);
            if (underReview.IsSuccess && underReview.Value is not null) all.AddRange(underReview.Value);

            return Ok(all.OrderByDescending(d => d.CreatedAt).ToList());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to fetch pending disputes for admin");
            return Ok(Array.Empty<DisputeResult>());
        }
    }

    /// <summary>
    /// Gets a specific dispute by ID for admin review.
    /// </summary>
    [HttpGet("{id:guid}")]
    [Authorize(Policy = Permissions.DisputesView)]
    [ProducesResponseType(typeof(DisputeResult), 200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> GetById(Guid id)
    {
        try
        {
            var result = await _disputeService.GetDisputeAsync(id);
            if (result.IsFailure || result.Value is null)
                return NotFound(new { message = "Dispute not found" });

            return Ok(result.Value);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to fetch dispute {Id}", id);
            return NotFound(new { message = "Dispute not found" });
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
    /// Admin resolves a dispute with resolution details.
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
}
