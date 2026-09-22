using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using PayGuard.Admin.Infrastructure;
using PayGuard.Admin.Application;
using PayGuard.AdminApi.Authorization;
using PayGuard.Identity.Domain;
using PayGuard.Shared.DTOs;
using PayGuard.Shared.Enums;
using IdentityDbContext = PayGuard.Identity.Infrastructure.IdentityDbContext;

namespace PayGuard.AdminApi.Controllers;

/// <summary>
/// Admin controller for scoring config version management with two-person approval workflow (§8).
///
/// Rules:
/// - SuperAdmins can create new config versions (sets CreatedBy = creating admin)
/// - A DIFFERENT SuperAdmin must approve before the config becomes active (ApprovedBy ≠ CreatedBy)
/// - Only approved configs are picked up by the scoring engine (see GetActiveConfigAsync enforcement)
/// - Config versions are versioned and never edited in place — changes require a new version
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = "AdminOnly")]
[EnableRateLimiting("Global")]
public class ScoringConfigAdminController : AdminBaseController
{
    private readonly AdminService _adminService;
    private readonly ILogger<ScoringConfigAdminController> _logger;

    public ScoringConfigAdminController(
        AdminService adminService,
        ILogger<ScoringConfigAdminController> logger)
    {
        _adminService = adminService;
        _logger = logger;
    }

    /// <summary>
    /// Lists all scoring config versions with their approval status.
    /// GET /api/v1/ScoringConfigAdmin
    /// </summary>
    [HttpGet]
    [Authorize(Policy = Permissions.ConfigView)]
    [ProducesResponseType(200)]
    public async Task<IActionResult> GetAllConfigVersions()
    {
        var idCtx = HttpContext.RequestServices
            .GetRequiredService<IdentityDbContext>();

        var configs = await idCtx.ScoringConfigVersions
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync();

        var creatorIds = configs.Select(c => c.CreatedBy).Distinct().ToList();
        var approverIds = configs.Where(c => c.ApprovedBy.HasValue).Select(c => c.ApprovedBy!.Value).Distinct().ToList();
        var allUserIds = creatorIds.Concat(approverIds).Distinct().ToList();

        var userManager = HttpContext.RequestServices
            .GetRequiredService<UserManager<ApplicationUser>>();

        var users = await userManager.Users
            .Where(u => allUserIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => $"{u.FirstName} {u.LastName}");

        return Ok(configs.Select(c => new
        {
            c.Id,
            c.VersionLabel,
            Status = c.ApprovedBy.HasValue
                ? (c.EffectiveTo.HasValue && c.EffectiveTo < DateTime.UtcNow ? "Expired" : "Active")
                : "Pending Approval",
            c.DefaultNewUserScore,
            c.RollingWindowTransactionCount,
            c.RollingWindowDays,
            c.VolumeModifierMax,
            c.DisputeMaxPenalty,
            c.DisputeCurveK,
            c.SeverityMinorQualityComplaint,
            c.SeverityItemNotAsDescribed,
            c.SeverityNonDeliveryConfirmed,
            c.SeverityConfirmedFraud,
            c.ExperienceDampeningFloor,
            c.ExperienceDampeningDecayRate,
            c.KycBoostValue,
            c.TierPoorMax,
            c.TierFairMax,
            c.TierGoodMax,
            c.TierStrongMax,
            c.HysteresisBand,
            c.MaxTierDropPerSingleEvent,
            c.ExperienceNewMax,
            c.ExperienceDevelopingMax,
            c.ExperienceExperiencedMax,
            c.EffectiveFrom,
            c.EffectiveTo,
            CreatedBy = users.GetValueOrDefault(c.CreatedBy) ?? c.CreatedBy.ToString(),
            ApprovedBy = c.ApprovedBy.HasValue
                ? (users.GetValueOrDefault(c.ApprovedBy.Value) ?? c.ApprovedBy.ToString())
                : null,
            c.CreatedAt
        }).ToList());
    }

    /// <summary>
    /// Creates a new scoring config version (pending approval).
    /// POST /api/v1/ScoringConfigAdmin
    /// Body: ScoringConfigCreateRequest
    /// </summary>
    [HttpPost]
    [Authorize(Policy = Permissions.ConfigEdit)]
    [ProducesResponseType(201)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> CreateConfigVersion([FromBody] ScoringConfigCreateRequest request)
    {
        var adminId = GetUserId();

        if (string.IsNullOrWhiteSpace(request.VersionLabel))
            return BadRequest(new ErrorResponse("Version label is required", 400));

        var idCtx = HttpContext.RequestServices
            .GetRequiredService<IdentityDbContext>();

        // Check for duplicate version label
        var existing = await idCtx.ScoringConfigVersions
            .AnyAsync(c => c.VersionLabel == request.VersionLabel);
        if (existing)
            return BadRequest(new ErrorResponse($"Version label '{request.VersionLabel}' already exists", 400));

        var config = new ScoringConfigVersion
        {
            VersionLabel = request.VersionLabel,
            DefaultNewUserScore = request.DefaultNewUserScore,
            RollingWindowTransactionCount = request.RollingWindowTransactionCount,
            RollingWindowDays = request.RollingWindowDays,
            VolumeModifierMax = request.VolumeModifierMax,
            DisputeMaxPenalty = request.DisputeMaxPenalty,
            DisputeCurveK = request.DisputeCurveK,
            SeverityMinorQualityComplaint = request.SeverityMinorQualityComplaint,
            SeverityItemNotAsDescribed = request.SeverityItemNotAsDescribed,
            SeverityNonDeliveryConfirmed = request.SeverityNonDeliveryConfirmed,
            SeverityConfirmedFraud = request.SeverityConfirmedFraud,
            ExperienceDampeningFloor = request.ExperienceDampeningFloor,
            ExperienceDampeningDecayRate = request.ExperienceDampeningDecayRate,
            KycBoostValue = request.KycBoostValue,
            TierPoorMax = request.TierPoorMax,
            TierFairMax = request.TierFairMax,
            TierGoodMax = request.TierGoodMax,
            TierStrongMax = request.TierStrongMax,
            HysteresisBand = request.HysteresisBand,
            MaxTierDropPerSingleEvent = request.MaxTierDropPerSingleEvent,
            ExperienceNewMax = request.ExperienceNewMax,
            ExperienceDevelopingMax = request.ExperienceDevelopingMax,
            ExperienceExperiencedMax = request.ExperienceExperiencedMax,
            EffectiveFrom = request.EffectiveFrom ?? DateTime.UtcNow,
            CreatedBy = adminId,
            ApprovedBy = null // Created pending — requires separate admin approval (§8)
        };

        idCtx.ScoringConfigVersions.Add(config);
        await idCtx.SaveChangesAsync();

        await _adminService.LogAdminActionAsync(new LogAdminActionCommand(
            adminId, "CreateScoringConfig", "ScoringConfigVersion", config.Id.ToString(),
            $"Created scoring config version '{request.VersionLabel}' (pending approval)"));

        _logger.LogInformation("Scoring config version '{Label}' created by admin {AdminId} (pending approval)",
            request.VersionLabel, adminId);

        return CreatedAtAction(nameof(GetAllConfigVersions), new { id = config.Id },
            new { message = $"Config version '{request.VersionLabel}' created. A different admin must approve it before it becomes active.", configId = config.Id });
    }

    /// <summary>
    /// Approves a pending scoring config version — sets ApprovedBy + EffectiveFrom.
    /// The approving admin MUST be different from the creating admin (two-person rule).
    /// POST /api/v1/ScoringConfigAdmin/{configId}/approve
    /// </summary>
    [HttpPost("{configId:guid}/approve")]
    [Authorize(Policy = Permissions.ConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> ApproveConfigVersion(Guid configId, [FromBody] ApproveConfigRequest request)
    {
        var adminId = GetUserId();
        var idCtx = HttpContext.RequestServices
            .GetRequiredService<IdentityDbContext>();

        var config = await idCtx.ScoringConfigVersions
            .FirstOrDefaultAsync(c => c.Id == configId);

        if (config is null)
            return NotFound(new ErrorResponse("Config version not found", 404));

        // Two-person approval rule: creator cannot approve their own config
        if (config.CreatedBy == adminId)
            return BadRequest(new ErrorResponse(
                "Two-person approval required: you cannot approve your own config version. Another admin must review and approve.", 400));

        // Config must be pending (not already approved)
        if (config.ApprovedBy.HasValue)
            return BadRequest(new ErrorResponse(
                $"This config version was already approved by admin {config.ApprovedBy}. Create a new version to make changes.", 400));

        config.ApprovedBy = adminId;
        config.EffectiveFrom = request.EffectiveFrom ?? DateTime.UtcNow;

        // If another config version was currently active, expire it
        var currentActive = await idCtx.ScoringConfigVersions
            .Where(c => c.Id != configId && c.ApprovedBy != null
                && (c.EffectiveTo == null || c.EffectiveTo > DateTime.UtcNow))
            .ToListAsync();

        foreach (var active in currentActive)
        {
            active.EffectiveTo = config.EffectiveFrom;
        }

        await idCtx.SaveChangesAsync();

        await _adminService.LogAdminActionAsync(new LogAdminActionCommand(
            adminId, "ApproveScoringConfig", "ScoringConfigVersion", config.Id.ToString(),
            $"Approved scoring config version '{config.VersionLabel}', superseding {currentActive.Count} previous versions"));

        _logger.LogInformation("Scoring config version '{Label}' approved by admin {AdminId} (creator={CreatorId})",
            config.VersionLabel, adminId, config.CreatedBy);

        return Ok(new
        {
            message = $"Config version '{config.VersionLabel}' approved and active as of {config.EffectiveFrom:O}.",
            configId = config.Id,
            effectiveFrom = config.EffectiveFrom,
            supersededVersions = currentActive.Count
        });
    }

    /// <summary>
    /// Returns the details of a specific scoring config version.
    /// GET /api/v1/ScoringConfigAdmin/{configId}
    /// </summary>
    [HttpGet("{configId:guid}")]
    [Authorize(Policy = Permissions.ConfigView)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> GetConfigVersion(Guid configId)
    {
        var idCtx = HttpContext.RequestServices
            .GetRequiredService<IdentityDbContext>();

        var config = await idCtx.ScoringConfigVersions
            .FirstOrDefaultAsync(c => c.Id == configId);

        if (config is null)
            return NotFound(new ErrorResponse("Config version not found", 404));

        return Ok(new
        {
            config.Id,
            config.VersionLabel,
            Status = config.ApprovedBy.HasValue
                ? (config.EffectiveTo.HasValue && config.EffectiveTo < DateTime.UtcNow ? "Expired" : "Active")
                : "Pending Approval",
            config.DefaultNewUserScore,
            config.RollingWindowTransactionCount,
            config.RollingWindowDays,
            config.VolumeModifierMax,
            config.DisputeMaxPenalty,
            config.DisputeCurveK,
            config.SeverityMinorQualityComplaint,
            config.SeverityItemNotAsDescribed,
            config.SeverityNonDeliveryConfirmed,
            config.SeverityConfirmedFraud,
            config.ExperienceDampeningFloor,
            config.ExperienceDampeningDecayRate,
            config.KycBoostValue,
            config.TierPoorMax,
            config.TierFairMax,
            config.TierGoodMax,
            config.TierStrongMax,
            config.HysteresisBand,
            config.MaxTierDropPerSingleEvent,
            config.ExperienceNewMax,
            config.ExperienceDevelopingMax,
            config.ExperienceExperiencedMax,
            config.EffectiveFrom,
            config.EffectiveTo,
            config.CreatedBy,
            config.ApprovedBy,
            config.CreatedAt
        });
    }
}

// ── Request DTOs ──────────────────────────────────────────────────

/// <summary>
/// Request body for creating a new scoring config version.
/// All parameters have sensible defaults matching the seed v1.0-initial version.
/// </summary>
public record ScoringConfigCreateRequest(
    string VersionLabel,
    int DefaultNewUserScore = 50,
    int RollingWindowTransactionCount = 30,
    int RollingWindowDays = 90,
    decimal VolumeModifierMax = 0.5m,
    int DisputeMaxPenalty = 60,
    decimal DisputeCurveK = 0.5m,
    decimal SeverityMinorQualityComplaint = 0.5m,
    decimal SeverityItemNotAsDescribed = 1.0m,
    decimal SeverityNonDeliveryConfirmed = 1.75m,
    decimal SeverityConfirmedFraud = 3.0m,
    decimal ExperienceDampeningFloor = 0.7m,
    decimal ExperienceDampeningDecayRate = 0.15m,
    int KycBoostValue = 10,
    int TierPoorMax = 29,
    int TierFairMax = 54,
    int TierGoodMax = 74,
    int TierStrongMax = 89,
    int HysteresisBand = 2,
    int MaxTierDropPerSingleEvent = 1,
    int ExperienceNewMax = 4,
    int ExperienceDevelopingMax = 49,
    int ExperienceExperiencedMax = 499,
    DateTime? EffectiveFrom = null);

/// <summary>
/// Request body for approving a scoring config version.
/// EffectiveFrom defaults to now if not specified.
/// </summary>
public record ApproveConfigRequest(
    DateTime? EffectiveFrom = null);
