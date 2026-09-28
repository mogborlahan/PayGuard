using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayGuard.Admin.Application;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using PayGuard.AdminApi.Authorization;
using PayGuard.AdminApi.Infrastructure;
using PayGuard.Dispute.Application;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Escrow.Services;
using PayGuard.Identity.Domain;
using PayGuard.KYC.Application;
using PayGuard.KYC.Infrastructure;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Payments.Application;
using PayGuard.Payments.Infrastructure;
using PayGuard.Payments.Domain;
using PayGuard.Shared.Enums;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.DTOs;

namespace PayGuard.AdminApi.Controllers;

/// <summary>
/// Administrative API — dashboard statistics, user management,
/// transaction oversight, KYC review, dispute resolution, and system configuration.
/// Restricted to Admin role users and localhost/VPN IPs only.
/// This API is consumed exclusively by the Admin Portal and is NOT accessible
/// from customer-facing applications.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = "AdminOnly")]
[EnableRateLimiting("Global")]
public class AdminController : AdminBaseController
{
    private readonly AdminService _adminService;
    private readonly ConfigurationService _configService;
    private readonly ApprovalService _approvalService;
    private readonly DashboardService _dashboard;
    private readonly EscrowService _escrowService;
    private readonly KYCService _kycService;
    private readonly DisputeService _disputeService;
    private readonly PaymentService _paymentService;
    private readonly RedisTokenBlacklistService _tokenBlacklist;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<IdentityRole<Guid>> _roleManager;
    private readonly EscrowDbContext _escrowDb;
    private readonly PaymentDbContext _paymentDb;
    private readonly ILogger<AdminController> _logger;

    public AdminController(
        AdminService adminService,
        ConfigurationService configService,
        ApprovalService approvalService,
        DashboardService dashboard,
        EscrowService escrowService,
        KYCService kycService,
        DisputeService disputeService,
        PaymentService paymentService,
        RedisTokenBlacklistService tokenBlacklist,
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole<Guid>> roleManager,
        EscrowDbContext escrowDb,
        PaymentDbContext paymentDb,
        ILogger<AdminController> logger)
    {
        _adminService = adminService;
        _configService = configService;
        _approvalService = approvalService;
        _dashboard = dashboard;
        _escrowService = escrowService;
        _kycService = kycService;
        _disputeService = disputeService;
        _paymentService = paymentService;
        _tokenBlacklist = tokenBlacklist;
        _userManager = userManager;
        _roleManager = roleManager;
        _escrowDb = escrowDb;
        _paymentDb = paymentDb;
        _logger = logger;
    }

    // ── Dashboard ─────────────────────────────────────────────────

    [HttpGet("dashboard")]
    [Authorize(Policy = Permissions.DashboardView)]
    [ProducesResponseType(typeof(DashboardMetricsResult), 200)]
    public async Task<IActionResult> GetDashboard()
    {
        var metrics = await _dashboard.GetMetricsAsync();
        return Ok(metrics);
    }

    [HttpGet("dashboard/delivery-stats")]
    [Authorize(Policy = Permissions.DashboardView)]
    [ProducesResponseType(typeof(DeliveryStatsResult), 200)]
    [ProducesResponseType(200)]
    public async Task<IActionResult> GetDashboardDeliveryStats()
    {
        var stats = await _dashboard.GetDeliveryStatsAsync();
        return Ok(stats);
    }

    [HttpGet("dashboard/trends")]
    [Authorize(Policy = Permissions.DashboardView)]
    [ProducesResponseType(typeof(IReadOnlyList<DashboardTrendResult>), 200)]
    public async Task<IActionResult> GetDashboardTrends([FromQuery] int days = 30)
    {
        var trends = await _dashboard.GetTrendsAsync(Math.Clamp(days, 7, 365));
        return Ok(trends);
    }

    [HttpGet("dashboard/sla")]
    [Authorize(Policy = Permissions.DashboardView)]
    [ProducesResponseType(typeof(SlaStatusResult), 200)]
    public async Task<IActionResult> GetDashboardSla()
    {
        var sla = await _dashboard.GetSlaStatusAsync();
        return Ok(sla);
    }

    [HttpGet("dashboard/sidebar")]
    [Authorize(Policy = Permissions.DashboardView)]
    [ProducesResponseType(typeof(SidebarCountsResult), 200)]
    public async Task<IActionResult> GetDashboardSidebar()
    {
        var counts = await _dashboard.GetSidebarCountsAsync();
        return Ok(counts);
    }

    [HttpGet("dashboard/telephony-costs")]
    [Authorize(Policy = Permissions.DashboardView)]
    [ProducesResponseType(200)]
    public async Task<IActionResult> GetTelephonyCosts([FromQuery] int days = 30)
    {
        var safeDays = Math.Clamp(days, 1, 365);
        var startDate = DateTime.UtcNow.AddDays(-safeDays);

        try
        {
            var costs = await _escrowDb.TelephonyCostLogs
                .Where(c => c.CreatedAt >= startDate)
                .GroupBy(c => c.Provider)
                .Select(g => new TelephonyCostByProviderResult(
                    g.Key,
                    g.Count(),
                    g.Sum(c => c.CallDurationMs),
                    g.Sum(c => (decimal?)(c.ActualCost ?? c.EstimatedCost)) ?? 0))
                .OrderByDescending(r => r.TotalCost)
                .ToListAsync();

            return Ok(new { items = costs, days = safeDays, totalCost = costs.Sum(c => c.TotalCost) });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load telephony costs");
            return Ok(new { items = Array.Empty<object>(), days = safeDays, totalCost = 0 });
        }
    }

    [HttpGet("dashboard/degraded-dependencies")]
    [Authorize(Policy = Permissions.DashboardView)]
    [ProducesResponseType(typeof(DegradedDependenciesResult), 200)]
    public async Task<IActionResult> GetDegradedDependencies()
    {
        var monitor = HttpContext.RequestServices.GetRequiredService<DependencyHealthMonitor>();
        var result = await monitor.GetHealthStatusAsync();
        return Ok(result);
    }

    // ── User Management ────────────────────────────────────────────

    // ── Role catalogue ─────────────────────────────────────────────

    /// <summary>
    /// The admin roles this deployment can actually grant, straight from the permission model.
    /// The Admin Portal kept its own hardcoded copy for the Teams page and the "add role" prompt;
    /// that copy offered "ComplianceOfficer" (a role nothing seeds and nothing grants) and omitted
    /// FraudAnalyst. Serving the list removes the second source of truth.
    /// </summary>
    [HttpGet("meta/roles")]
    [Authorize(Policy = Permissions.UsersView)]
    [ProducesResponseType(200)]
    public IActionResult GetAssignableRoles() => Ok(new { roles = RolePermissions.AssignableRoles });

    [HttpGet("users")]
    [Authorize(Policy = Permissions.UsersView)]
    [ProducesResponseType(typeof(AdminPagedResponse<AdminUserDto>), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> GetUsers(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? search = null,
        [FromQuery] string? role = null)
    {
        var safePageSize = Math.Clamp(pageSize, 1, 200);
        var skip = (Math.Max(page, 1) - 1) * safePageSize;

        IQueryable<ApplicationUser> query = _userManager.Users
            .AsNoTracking()
            .OrderByDescending(u => u.CreatedAt);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var normalizedSearch = search.Trim();
            query = query.Where(u =>
                (u.Email != null && u.Email.Contains(normalizedSearch)) ||
                (u.PhoneNumber != null && u.PhoneNumber.Contains(normalizedSearch)) ||
                u.FirstName.Contains(normalizedSearch) ||
                u.LastName.Contains(normalizedSearch) ||
                (u.EscrowIdentityId != null && u.EscrowIdentityId.Contains(normalizedSearch)));
        }

        var allUsers = await query.Take(10000).ToListAsync();
        var filteredUsers = new List<ApplicationUser>();

        foreach (var user in allUsers)
        {
            var roles = await _userManager.GetRolesAsync(user);
            var isAdmin = roles.Any(r => r.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase)
                                      || r.Equals("Admin", StringComparison.OrdinalIgnoreCase));

            if (string.IsNullOrWhiteSpace(role))
            {
                // No filter — include all users
                filteredUsers.Add(user);
            }
            else if (role.Equals("team", StringComparison.OrdinalIgnoreCase))
            {
                // Team members = admin users only
                if (isAdmin) filteredUsers.Add(user);
            }
            else if (role.Equals("app", StringComparison.OrdinalIgnoreCase))
            {
                // App users = non-admin users only
                if (!isAdmin) filteredUsers.Add(user);
            }
            else
            {
                filteredUsers.Add(user);
            }
        }

        var total = filteredUsers.Count;
        var pagedUsers = filteredUsers.Skip(skip).Take(safePageSize).ToList();
        var items = pagedUsers.Select(u => MapUser(u, (Array.Empty<string>()))).ToList();

        // Populate roles for display
        for (var i = 0; i < items.Count; i++)
        {
            var u = pagedUsers[i];
            items[i] = MapUser(u, (await _userManager.GetRolesAsync(u)).ToList());
        }

        return Ok(new AdminPagedResponse<AdminUserDto>(Math.Max(page, 1), safePageSize, total, items));
    }

    [HttpGet("users/{id:guid}")]
    [Authorize(Policy = Permissions.UsersView)]
    [ProducesResponseType(typeof(AdminUserDto), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> GetUser(Guid id)
    {
        var user = await _userManager.FindByIdAsync(id.ToString());
        if (user is null)
            return NotFound(new ErrorResponse("User not found", 404));

        return Ok(MapUser(user, (await _userManager.GetRolesAsync(user)).ToList()));
    }

    [HttpPut("users/{id:guid}/kyc-status")]
    [Authorize(Policy = Permissions.KycApprove)]
    [ProducesResponseType(typeof(AdminUserDto), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> UpdateUserKycStatus(Guid id, [FromBody] UpdateUserKycStatusRequest request)
    {
        if (!Enum.TryParse<KYCStatus>(request.Status, true, out var status))
            return BadRequest(new ErrorResponse("Invalid KYC status", 400));

        var user = await _userManager.FindByIdAsync(id.ToString());
        if (user is null)
            return NotFound(new ErrorResponse("User not found", 404));

        user.KYCStatus = status;
        user.TrustScore = status switch
        {
            KYCStatus.Verified => Math.Min(user.TrustScore + 10, 100),
            KYCStatus.Rejected => Math.Max(user.TrustScore - 10, 0),
            _ => user.TrustScore
        };

        var identityResult = await _userManager.UpdateAsync(user);
        if (!identityResult.Succeeded)
            return BadRequest(new ErrorResponse(string.Join("; ", identityResult.Errors.Select(e => e.Description)), 400));

        await LogAsync(GetUserId(), "UpdateUserKycStatus", "ApplicationUser", id.ToString(), $"Set KYC status to {status}");
        return Ok(MapUser(user, (await _userManager.GetRolesAsync(user)).ToList()));
    }

    [HttpPut("users/{id:guid}/trust-score")]
    [Authorize(Policy = Permissions.KycApprove)]
    [ProducesResponseType(typeof(AdminUserDto), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> UpdateUserTrustScore(Guid id, [FromBody] UpdateUserTrustScoreRequest request)
    {
        var user = await _userManager.FindByIdAsync(id.ToString());
        if (user is null)
            return NotFound(new ErrorResponse("User not found", 404));

        user.TrustScore = Math.Clamp(request.TrustScore, 0, 100);
        var identityResult = await _userManager.UpdateAsync(user);
        if (!identityResult.Succeeded)
            return BadRequest(new ErrorResponse(string.Join("; ", identityResult.Errors.Select(e => e.Description)), 400));

        await LogAsync(GetUserId(), "UpdateUserTrustScore", "ApplicationUser", id.ToString(), $"Set trust score to {user.TrustScore}");
        return Ok(MapUser(user, (await _userManager.GetRolesAsync(user)).ToList()));
    }

    [HttpPost("users/{id:guid}/roles")]
    [Authorize(Policy = Permissions.UsersManageRoles)]
    [ProducesResponseType(typeof(AdminUserDto), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> AddUserRole(Guid id, [FromBody] SetUserRoleRequest request)
    {
        // Validated against the permission model, not just the UserRole enum: the enum also
        // carries Buyer/Seller, which are not admin roles.
        if (!RolePermissions.TryGetCanonicalRole(request.Role, out var roleName))
            return BadRequest(new ErrorResponse(
                $"Invalid role '{request.Role}'. Valid: {string.Join(", ", RolePermissions.AssignableRoles)}", 400));

        var user = await _userManager.FindByIdAsync(id.ToString());
        if (user is null)
            return NotFound(new ErrorResponse("User not found", 404));

        if (!await _roleManager.RoleExistsAsync(roleName))
        {
            var createResult = await _roleManager.CreateAsync(new IdentityRole<Guid>
            {
                Id = Guid.NewGuid(),
                Name = roleName,
                NormalizedName = roleName.ToUpperInvariant(),
                ConcurrencyStamp = Guid.NewGuid().ToString("N")
            });

            if (!createResult.Succeeded)
                return BadRequest(new ErrorResponse(string.Join("; ", createResult.Errors.Select(e => e.Description)), 400));
        }

        var identityResult = await _userManager.AddToRoleAsync(user, roleName);
        if (!identityResult.Succeeded)
            return BadRequest(new ErrorResponse(string.Join("; ", identityResult.Errors.Select(e => e.Description)), 400));

        await LogAsync(GetUserId(), "AddUserRole", "ApplicationUser", id.ToString(), $"Added role {roleName}");
        return Ok(MapUser(user, (await _userManager.GetRolesAsync(user)).ToList()));
    }

    [HttpPost("users/{id:guid}/revoke-tokens")]
    [Authorize(Policy = Permissions.UsersRevokeTokens)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> RevokeUserTokens(Guid id)
    {
        var user = await _userManager.FindByIdAsync(id.ToString());
        if (user is null)
            return NotFound(new ErrorResponse("User not found", 404));

        await _tokenBlacklist.RevokeAllUserTokensAsync(id);
        await LogAsync(GetUserId(), "RevokeUserTokens", "ApplicationUser", id.ToString(), "All tokens revoked");

        return Ok(new { message = $"All tokens revoked for user {id}" });
    }

    [HttpPost("users/{id:guid}/clear-device")]
    [Authorize(Policy = Permissions.UsersRevokeTokens)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> ClearDeviceBinding(Guid id)
    {
        var user = await _userManager.FindByIdAsync(id.ToString());
        if (user is null)
            return NotFound(new ErrorResponse("User not found", 404));

        user.DeviceId = null;
        var identityResult = await _userManager.UpdateAsync(user);
        if (!identityResult.Succeeded)
            return BadRequest(new ErrorResponse(string.Join("; ", identityResult.Errors.Select(e => e.Description)), 400));

        await _tokenBlacklist.RevokeAllUserTokensAsync(id);
        await LogAsync(GetUserId(), "ClearDeviceBinding", "ApplicationUser", id.ToString(), "Device binding cleared");

        return Ok(new { message = $"Device binding cleared for user {id}" });
    }

    // ── User Sessions (active role, device, force-revoke) ────────────────
    // Ops visibility into identity.user_sessions: which role each session was
    // minted for (ActiveRole — the role token refresh preserves), device/IP, and
    // lifecycle state. Force-revoke is the surgical counterpart to revoke-tokens
    // (which kills every session for the user).

    [HttpGet("sessions")]
    [Authorize(Policy = Permissions.UsersView)]
    [ProducesResponseType(200)]
    public async Task<IActionResult> GetUserSessions(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null,
        [FromQuery] string? search = null)
    {
        var service = HttpContext.RequestServices.GetRequiredService<UserSessionAdminService>();
        var (items, totalCount) = await service.GetSessionsAsync(page, pageSize, status, search);
        return Ok(new { items, totalCount });
    }

    [HttpPost("sessions/{id:guid}/revoke")]
    [Authorize(Policy = Permissions.UsersRevokeTokens)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> RevokeUserSession(Guid id, [FromBody] RevokeUserSessionRequest? request)
    {
        var adminId = GetUserId();
        var service = HttpContext.RequestServices.GetRequiredService<UserSessionAdminService>();

        var result = await service.RevokeSessionAsync(id, adminId, request?.Reason);
        if (result.IsFailure)
        {
            var notFound = result.Error?.StartsWith("Session not found", StringComparison.OrdinalIgnoreCase) ?? false;
            return notFound
                ? NotFound(new ErrorResponse(result.Error!, 404))
                : BadRequest(new ErrorResponse(result.Error!, 400));
        }

        await LogAsync(adminId, "RevokeUserSession", "UserSession", id.ToString(),
            request?.Reason ?? "Revoked by admin");

        return Ok(new { message = "Session revoked — the user will be logged out on their next request." });
    }

    [HttpDelete("users/{id:guid}")]
    [Authorize(Policy = Permissions.UsersDelete)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> DeleteUser(Guid id, [FromBody] DeleteUserRequest? request)
    {
        // Users.Delete is granted ONLY to SuperAdmin (RolePermissions) — deletion is
        // destructive and must never be reachable by the SupportAgent/FraudAnalyst
        // roles that hold Users.Suspend.
        var adminId = GetUserId();

        if (adminId == id)
            return BadRequest(new ErrorResponse("You cannot delete your own account.", 400));

        var user = await _userManager.FindByIdAsync(id.ToString());
        if (user is null)
            return NotFound(new ErrorResponse("User not found", 404));

        // Never allow deleting the last SuperAdmin — that would lock every
        // SuperAdmin-only capability (config governance, kill switch, deletion).
        if (await _userManager.IsInRoleAsync(user, "SuperAdmin"))
        {
            var superAdmins = await _userManager.GetUsersInRoleAsync("SuperAdmin");
            if (superAdmins.Count <= 1)
                return BadRequest(new ErrorResponse("Cannot delete the last SuperAdmin. Promote another SuperAdmin first.", 400));
        }

        var email = user.Email ?? id.ToString();

        // Revoke all tokens before deletion
        await _tokenBlacklist.RevokeAllUserTokensAsync(id);

        // Try hard delete; if FK constraints prevent it, fall back to soft-delete (disable + anonymize)
        try
        {
            var identityResult = await _userManager.DeleteAsync(user);
            if (!identityResult.Succeeded)
            {
                // If delete fails due to FK constraints, fall back to soft-delete
                user.LockoutEnabled = true;
                user.LockoutEnd = DateTimeOffset.MaxValue;
                user.Email = $"deleted-{id:N}"[..Math.Min(50, $"deleted-{id:N}".Length)] + "@deleted";
                user.UserName = user.Email;
                user.PhoneNumber = null;
                user.FirstName = "Deleted";
                user.LastName = "User";
                await _userManager.UpdateAsync(user);

                await LogAsync(adminId, "DeleteUser", "ApplicationUser", id.ToString(), $"Soft-delete user {email} (FK constraints prevented hard delete)");
                return Ok(new { message = $"User {email} has been disabled and anonymized (hard delete blocked by existing references)" });
            }
        }
        catch (Exception ex)
        {
            // FK constraint or other error - soft delete instead
            _logger.LogWarning(ex, "Hard delete failed for user {UserId}, falling back to soft-delete", id);
            user.LockoutEnabled = true;
            user.LockoutEnd = DateTimeOffset.MaxValue;
            user.Email = $"deleted-{id:N}"[..Math.Min(50, $"deleted-{id:N}".Length)] + "@deleted";
            user.UserName = user.Email;
            user.PhoneNumber = null;
            user.FirstName = "Deleted";
            user.LastName = "User";
            await _userManager.UpdateAsync(user);

            await LogAsync(adminId, "DeleteUser", "ApplicationUser", id.ToString(), $"Soft-delete user {email} (hard delete failed: {ex.Message})");
            return Ok(new { message = $"User {email} has been disabled and anonymized (hard delete unavailable)" });
        }

        await LogAsync(adminId, "DeleteUser", "ApplicationUser", id.ToString(),
            $"Permanent delete of user {email}. Reason: {request?.Reason ?? "not provided"}");

        return Ok(new { message = $"User {email} has been permanently deleted" });
    }

    [HttpPost("users/{id:guid}/disable")]
    [Authorize(Policy = Permissions.UsersSuspend)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> DisableUser(Guid id, [FromBody] DisableUserRequest request)
    {
        var user = await _userManager.FindByIdAsync(id.ToString());
        if (user is null)
            return NotFound(new ErrorResponse("User not found", 404));

        user.LockoutEnabled = true;
        user.LockoutEnd = DateTimeOffset.MaxValue;

        var identityResult = await _userManager.UpdateAsync(user);
        if (!identityResult.Succeeded)
            return BadRequest(new ErrorResponse(string.Join("; ", identityResult.Errors.Select(e => e.Description)), 400));

        await _tokenBlacklist.RevokeAllUserTokensAsync(id);

        var reason = request.Reason ?? "No reason provided";
        await LogAsync(GetUserId(), "DisableUser", "ApplicationUser", id.ToString(), reason);

        return Ok(new { message = $"User {id} has been disabled", reason });
    }

    [HttpPost("users/{id:guid}/enable")]
    [Authorize(Policy = Permissions.UsersSuspend)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> EnableUser(Guid id)
    {
        var user = await _userManager.FindByIdAsync(id.ToString());
        if (user is null)
            return NotFound(new ErrorResponse("User not found", 404));

        if (user.LockoutEnd is null || user.LockoutEnd <= DateTimeOffset.UtcNow)
            return BadRequest(new ErrorResponse("User is not currently disabled", 400));

        user.LockoutEnd = null;
        user.AccessFailedCount = 0;

        var identityResult = await _userManager.UpdateAsync(user);
        if (!identityResult.Succeeded)
            return BadRequest(new ErrorResponse(string.Join("; ", identityResult.Errors.Select(e => e.Description)), 400));

        await _tokenBlacklist.ClearUserBlacklistAsync(id);

        await LogAsync(GetUserId(), "EnableUser", "ApplicationUser", id.ToString(), "User enabled");

        return Ok(new { message = $"User {id} has been enabled" });
    }

    [HttpDelete("users/{id:guid}/roles/{role}")]
    [Authorize(Policy = Permissions.UsersManageRoles)]
    [ProducesResponseType(typeof(AdminUserDto), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> RemoveUserRole(Guid id, string role)
    {
        if (!Enum.TryParse<UserRole>(role, true, out _))
            return BadRequest(new ErrorResponse("Invalid role", 400));

        var user = await _userManager.FindByIdAsync(id.ToString());
        if (user is null)
            return NotFound(new ErrorResponse("User not found", 404));

        var identityResult = await _userManager.RemoveFromRoleAsync(user, role);
        if (!identityResult.Succeeded)
            return BadRequest(new ErrorResponse(string.Join("; ", identityResult.Errors.Select(e => e.Description)), 400));

        await LogAsync(GetUserId(), "RemoveUserRole", "ApplicationUser", id.ToString(), $"Removed role {role}");
        return Ok(MapUser(user, (await _userManager.GetRolesAsync(user)).ToList()));
    }

    [HttpPost("users/invite")]
    [Authorize(Policy = Permissions.UsersManageRoles)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> InviteAdmin([FromBody] InviteAdminRequest request)
    {
        var adminId = GetUserId();
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();

        // The role used to be taken verbatim and, if unknown, CREATED on the spot — so any caller
        // with UsersManageRoles could invent a role name, and the name was interpolated straight
        // into a JSON config value. Validate against the permission model and use its spelling.
        if (!RolePermissions.TryGetCanonicalRole(request.Role, out var invitedRole))
            return BadRequest(new ErrorResponse(
                $"Invalid role '{request.Role}'. Valid: {string.Join(", ", RolePermissions.AssignableRoles)}", 400));

        // Check if user already exists
        var existingUser = await _userManager.FindByEmailAsync(normalizedEmail);
        if (existingUser is not null)
        {
            var existingRoles = await _userManager.GetRolesAsync(existingUser);
            var isAlreadyAdmin = existingRoles.Any(r => r.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase)
                                                     || r.Equals("Admin", StringComparison.OrdinalIgnoreCase));
            if (isAlreadyAdmin)
                return BadRequest(new ErrorResponse("This user is already an admin team member", 400));

            // User exists but isn't admin - add the requested role. The role is seeded at startup
            // from the role model, so a missing one is a deployment problem, not an invitation to
            // create it here.
            if (!await _roleManager.RoleExistsAsync(invitedRole))
                return BadRequest(new ErrorResponse(
                    $"Role '{invitedRole}' is not provisioned in this environment. Valid: {string.Join(", ", RolePermissions.AssignableRoles)}", 400));

            var addResult = await _userManager.AddToRoleAsync(existingUser, invitedRole);
            if (!addResult.Succeeded)
                return BadRequest(new ErrorResponse(string.Join("; ", addResult.Errors.Select(e => e.Description)), 400));

            await LogAsync(adminId, "InviteAdmin", "ApplicationUser", existingUser.Id.ToString(),
                $"Granted {invitedRole} role to existing user {normalizedEmail}");

            // Send notification about new role
            try
            {
                var notificationService = HttpContext.RequestServices.GetRequiredService<NotificationService>();
                await notificationService.SendAsync(new SendNotificationCommand(
                    existingUser.Id, "admin.role_granted", "in-app", normalizedEmail,
                    "Admin Team Access Granted",
                    $"You have been granted the {invitedRole} role in the PayGuard Admin Portal. You can now sign in at the admin login page."));
            }
            catch { /* notification is best-effort */ }

            return Ok(new { message = $"Admin role '{invitedRole}' has been granted to {normalizedEmail}" });
        }

        // User doesn't exist — store a pending invite via config and log
        var emailHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(normalizedEmail)));
        var inviteKey = $"admin_invite_{emailHash}";
        // Serialized, not interpolated: the previous string-building let a role or email containing
        // a quote break out of the JSON written into the config value.
        var invitePayload = JsonSerializer.Serialize(new
        {
            email = normalizedEmail,
            role = invitedRole,
            invitedBy = adminId,
            timestamp = DateTime.UtcNow
        });
        await _configService.SetConfigurationAsync(new SetConfigurationCommand(
            inviteKey, invitePayload, $"Admin invite for {normalizedEmail}", adminId)
        {
            Tier = (int)ConfigTier.Standard,
            IsSecret = false
        });

        await LogAsync(adminId, "InviteAdmin", "PendingInvite", normalizedEmail,
            $"Invited {normalizedEmail} with role {invitedRole} (user does not exist yet, invite stored in config)");

        return Ok(new
        {
            message = $"Invitation recorded for {normalizedEmail}. When they sign up, grant them the {invitedRole} role from the user management panel.",
            email = normalizedEmail,
            role = invitedRole
        });
    }

    /// <summary>
    /// Creates a new admin team member with a generated strong password and mandatory password change on first sign-in.
    /// Replaces the invitation flow with immediate account creation.
    /// </summary>
    [HttpPost("users/create-admin")]
    [Authorize(Policy = Permissions.UsersManageRoles)]
    [ProducesResponseType(typeof(CreateAdminResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> CreateAdminTeamMember([FromBody] CreateAdminRequest request)
    {
        var adminId = GetUserId();
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();

        // Check if user already exists
        var existingUser = await _userManager.FindByEmailAsync(normalizedEmail);
        if (existingUser is not null)
            return BadRequest(new ErrorResponse("A user with this email already exists", 400));

        // Validate the role against the permission model (single source of truth) and use its
        // canonical spelling. A hardcoded list here previously offered "ComplianceOfficer" (which
        // nothing seeds or grants) and omitted FraudAnalyst.
        if (!RolePermissions.TryGetCanonicalRole(request.Role, out var requestedRole))
            return BadRequest(new ErrorResponse(
                $"Invalid role '{request.Role}'. Valid: {string.Join(", ", RolePermissions.AssignableRoles)}", 400));

        // Generate a strong random password
        var password = GenerateStrongPassword();

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = normalizedEmail,
            Email = normalizedEmail,
            FirstName = request.FirstName ?? "New",
            LastName = request.LastName ?? "Admin",
            PhoneNumber = request.PhoneNumber,
            EmailConfirmed = true,
            UserType = PayGuard.Shared.Enums.UserType.Backend,
            CreatedAt = DateTime.UtcNow,
            MustChangePassword = true // Mandatory password change on first sign-in
        };

        var createResult = await _userManager.CreateAsync(user, password);
        if (!createResult.Succeeded)
            return BadRequest(new ErrorResponse(string.Join("; ", createResult.Errors.Select(e => e.Description)), 400));

        // The role is seeded at startup from the role model; a missing one is a deployment
        // problem, not something to invent here.
        var roleName = requestedRole;
        if (!await _roleManager.RoleExistsAsync(roleName))
        {
            await _userManager.DeleteAsync(user);
            return BadRequest(new ErrorResponse(
                $"Role '{roleName}' is not provisioned in this environment. Valid: {string.Join(", ", RolePermissions.AssignableRoles)}", 400));
        }

        var addResult = await _userManager.AddToRoleAsync(user, roleName);
        if (!addResult.Succeeded)
        {
            // Roll back user creation
            await _userManager.DeleteAsync(user);
            return BadRequest(new ErrorResponse(string.Join("; ", addResult.Errors.Select(e => e.Description)), 400));
        }

        await LogAsync(adminId, "CreateAdminTeamMember", "ApplicationUser", user.Id.ToString(),
            $"Created admin team member {normalizedEmail} with role {roleName}");

        _logger.LogInformation("Admin team member created: {Email} with role {Role} by admin {AdminId}",
            normalizedEmail, roleName, adminId);

        return Ok(new CreateAdminResult
        {
            UserId = user.Id,
            Email = normalizedEmail,
            Role = roleName,
            TemporaryPassword = password,
            Message = $"Admin team member created successfully. The user must change their password on first sign-in."
        });
    }

    /// <summary>
    /// Generates a cryptographically strong random password (16 chars, mixed case + digits + special).
    /// </summary>
    internal static string GenerateStrongPassword()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string lower = "abcdefghijkmnopqrstuvwxyz";
        const string digits = "23456789";
        const string special = "!@#$%&*()_+-=[]{}|;:,.<>?";
        const string all = upper + lower + digits + special;

        var chars = new char[16];

        // Ensure at least one of each category (cryptographically secure RNG)
        chars[0] = upper[RandomNumberGenerator.GetInt32(upper.Length)];
        chars[1] = lower[RandomNumberGenerator.GetInt32(lower.Length)];
        chars[2] = digits[RandomNumberGenerator.GetInt32(digits.Length)];
        chars[3] = special[RandomNumberGenerator.GetInt32(special.Length)];

        // Fill the rest randomly
        for (int i = 4; i < 16; i++)
            chars[i] = all[RandomNumberGenerator.GetInt32(all.Length)];

        // Shuffle (cryptographically secure)
        for (int i = chars.Length - 1; i > 0; i--)
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }

        return new string(chars);
    }

    // ── Transaction Management ─────────────────────────────────────

    [HttpGet("transactions")]
    [Authorize(Policy = Permissions.TransactionsView)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> GetTransactions(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? status = null,
        [FromQuery] string? search = null)
    {
        var safePageSize = Math.Clamp(pageSize, 1, 200);
        TransactionStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<TransactionStatus>(status, true, out var parsed))
                return BadRequest(new ErrorResponse("Invalid transaction status", 400));

            parsedStatus = parsed;
        }

        var result = await _escrowService.GetAllTransactionsAsync(page, safePageSize, parsedStatus, search);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        // Get total count for pagination metadata (separate query)
        long totalCount = 0;
        try
        {
            IQueryable<PayGuard.Escrow.Domain.Transaction> countQuery = _escrowDb.Transactions;
            if (parsedStatus is not null)
                countQuery = countQuery.Where(t => t.Status == parsedStatus);
            totalCount = await countQuery.LongCountAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to count transactions");
        }

        var items = await EnrichWithUserNames(result.Value ?? []);

        return Ok(new AdminPagedResponse<PayGuard.Escrow.Application.TransactionDetailResult>(
            Math.Max(page, 1), safePageSize, (int)totalCount, items));
    }

    [HttpGet("transactions/fraud-flagged")]
    [Authorize(Policy = Permissions.TransactionsView)]
    [ProducesResponseType(typeof(IReadOnlyList<TransactionDetailResult>), 200)]
    public async Task<IActionResult> GetFraudFlaggedTransactions(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
    {
        var result = await _escrowService.GetFraudFlaggedTransactionsAsync(page, pageSize);
        return Ok(result.Value ?? []);
    }

    [HttpGet("transactions/{id:guid}")]
    [Authorize(Policy = Permissions.TransactionsView)]
    [ProducesResponseType(typeof(TransactionDetailResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> GetTransaction(Guid id)
    {
        var result = await _escrowService.GetTransactionAsync(id);
        if (result.IsFailure)
            return NotFound(new ErrorResponse(result.Error!, 404));

        var enriched = await EnrichWithUserNames(new[] { result.Value! });
        return Ok(enriched[0]);
    }

    /// <summary>
    /// Returns the full physical-delivery record for a transaction (dispatch type, pickup
    /// station, courier tracking, still-waiting pings, IVR call references, flagged-for-review
    /// state) so ops can resolve dispatch complaints without guessing from the status badge.
    /// GET /api/v1/admin/transactions/{id}/delivery
    ///
    /// This is one of the two deliberate exceptions to party-scoped projection: a dispute
    /// reviewer needs both halves of the split code to investigate a delivery, and without them
    /// they would be inferring what happened from the status badge. Gated by
    /// <see cref="Permissions.TransactionsView"/>; the customer endpoint
    /// (<c>GET /api/v1/delivery/{id}/delivery</c>) is the one that is party-scoped.
    /// </summary>
    [HttpGet("transactions/{id:guid}/delivery")]
    [Authorize(Policy = Permissions.TransactionsView)]
    [ProducesResponseType(typeof(DeliveryRecordDetailResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> GetTransactionDelivery(Guid id)
    {
        var deliveryService = HttpContext.RequestServices.GetRequiredService<DeliveryService>();
        var result = await deliveryService.GetDeliveryWithBothPinsAsync(id);
        if (result is null)
            return NotFound(new ErrorResponse("No delivery record found for this transaction", 404));

        return Ok(result);
    }

    [HttpPost("transactions/{id:guid}/cancel")]
    [Authorize(Policy = Permissions.TransactionsCancel)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> CancelTransaction(Guid id, [FromBody] CancelTransactionRequest request)
    {
        var result = await _escrowService.AdminCancelTransactionAsync(id, request.Reason);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        var detail = await _escrowService.GetTransactionAsync(id);
        await LogAsync(GetUserId(), "CancelTransaction", "Transaction", id.ToString(), request.Reason);
        return Ok(result.Value);
    }

    [HttpPost("transactions/{id:guid}/refund")]
    [Authorize(Policy = Permissions.TransactionsRefund)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> RefundTransaction(Guid id, [FromBody] RefundTransactionRequest request)
    {
        var result = await _escrowService.AdminRefundTransactionAsync(id, request.Reason);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        var detail = await _escrowService.GetTransactionAsync(id);
        await LogAsync(GetUserId(), "RefundTransaction", "Transaction", id.ToString(), request.Reason);
        return Ok(result.Value);
    }

    [HttpPost("transactions/{id:guid}/release")]
    [Authorize(Policy = Permissions.TransactionsRelease)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ReleaseTransactionFunds(Guid id, [FromBody] ReleaseFundsRequest request)
    {
        var result = await _escrowService.AdminReleaseFundsAsync(id, request.SettlementRef);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        var detail = await _escrowService.GetTransactionAsync(id);
        await LogAsync(GetUserId(), "ReleaseTransactionFunds", "Transaction", id.ToString(), request.SettlementRef);
        return Ok(result.Value);
    }

    // Pinging on the buyer's behalf extends the auto-release window — a state change, not a read.
    // It used to require only TransactionsView, which read-only roles (Viewer) hold. It then moved
    // to Transactions.Manage, which also gates ledger-split configuration, ledger reconciliation and
    // payment-ops retry — so support could not press it without holding capabilities well beyond
    // their remit. Transactions.Ping is that one action, granted to SuperAdmin/Admin/SupportAgent.
    [HttpPost("transactions/{id:guid}/still-waiting")]
    [Authorize(Policy = Permissions.TransactionsPing)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> PingStillWaiting(Guid id)
    {
        var adminId = GetUserId();
        var deliveryService = HttpContext.RequestServices.GetRequiredService<DeliveryService>();
        var result = await deliveryService.PingStillWaitingAsync(new PingStillWaitingCommand(id, adminId));
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await LogAsync(adminId, "PingStillWaiting", "Transaction", id.ToString(), "Admins pinged still-waiting on behalf of buyer");
        return Ok(result.Value);
    }

    // ── Dispute Resolution ─────────────────────────────────────────

    [HttpPost("transactions/{id:guid}/disputes/{disputeId:guid}/resolve-seller")]
    [Authorize(Policy = Permissions.DisputesResolve)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ResolveDisputeForSeller(Guid id, Guid disputeId, [FromBody] ResolveSellerRequest request)
    {
        var adminId = GetUserId();
        var escrowResult = await _escrowService.ResolveDisputeForSellerAsync(
            new ResolveDisputeForSellerCommand(id, disputeId, adminId, request.SettlementRef));

        if (escrowResult.IsFailure)
            return BadRequest(new ErrorResponse(escrowResult.Error!, 400));

        var disputeResult = await _disputeService.ResolveDisputeAsync(
            new ResolveDisputeCommand(disputeId, adminId, "Released to seller", request.Severity, request.FaultParty, $"Settlement reference: {request.SettlementRef}"));

        if (disputeResult.IsFailure)
            return BadRequest(new ErrorResponse(disputeResult.Error!, 400));

        var detail = await _escrowService.GetTransactionAsync(id);
        await LogAsync(adminId, "ResolveDisputeForSeller", "Dispute", disputeId.ToString(), $"Transaction {id} released to seller");
        return Ok(new { transaction = escrowResult.Value, dispute = disputeResult.Value });
    }

    [HttpPost("transactions/{id:guid}/disputes/{disputeId:guid}/resolve-buyer")]
    [Authorize(Policy = Permissions.DisputesResolve)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ResolveDisputeForBuyer(Guid id, Guid disputeId, [FromBody] ResolveBuyerRequest request)
    {
        var adminId = GetUserId();
        var escrowResult = await _escrowService.ResolveDisputeForBuyerAsync(
            new ResolveDisputeForBuyerCommand(id, disputeId, adminId, request.Reason));

        if (escrowResult.IsFailure)
            return BadRequest(new ErrorResponse(escrowResult.Error!, 400));

        var disputeResult = await _disputeService.ResolveDisputeAsync(
            new ResolveDisputeCommand(disputeId, adminId, "Refunded to buyer", request.Severity, request.FaultParty, request.Reason));

        if (disputeResult.IsFailure)
            return BadRequest(new ErrorResponse(disputeResult.Error!, 400));

        var detail = await _escrowService.GetTransactionAsync(id);
        await LogAsync(adminId, "ResolveDisputeForBuyer", "Dispute", disputeId.ToString(), request.Reason);
        return Ok(new { transaction = escrowResult.Value, dispute = disputeResult.Value });
    }

    // ── KYC Management ─────────────────────────────────────────────

    [HttpGet("kyc/pending")]
    [Authorize(Policy = Permissions.KycView)]
    [ProducesResponseType(typeof(IReadOnlyList<KycDocumentResult>), 200)]
    public async Task<IActionResult> GetPendingKycReviews()
    {
        var result = await _kycService.GetPendingReviewsAsync();
        return Ok(result.Value ?? []);
    }

    [HttpPost("kyc/{documentId:guid}/approve")]
    [Authorize(Policy = Permissions.KycApprove)]
    [ProducesResponseType(typeof(KycDocumentResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ApproveKycDocument(Guid documentId)
    {
        var adminId = GetUserId();
        var result = await _kycService.ReviewDocumentAsync(new ReviewDocumentCommand(
            documentId, adminId, true, null, "Approved by admin"));

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await UpdateUserKycAfterReview(result.Value!.UserId, KYCStatus.Verified);
        await LogAsync(adminId, "ApproveKycDocument", "KYCDocument", documentId.ToString(), "Approved");
        return Ok(result.Value);
    }

    [HttpPost("kyc/{documentId:guid}/reject")]
    [Authorize(Policy = Permissions.KycReject)]
    [ProducesResponseType(typeof(KycDocumentResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> RejectKycDocument(Guid documentId, [FromBody] ReviewDocumentRequest request)
    {
        var adminId = GetUserId();
        var result = await _kycService.ReviewDocumentAsync(new ReviewDocumentCommand(
            documentId, adminId, false, request.RejectionReason, request.Notes));

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await UpdateUserKycAfterReview(result.Value!.UserId, KYCStatus.Rejected);
        await LogAsync(adminId, "RejectKycDocument", "KYCDocument", documentId.ToString(), request.RejectionReason);
        return Ok(result.Value);
    }

    // ── Payments ───────────────────────────────────────────────────

    // NOTE: Dispute endpoints (pending, get, escalate, resolve, dismiss) are
    // handled by the dedicated DisputesController at api/v1/admin/disputes/*
    // to avoid ambiguous route conflicts.

    [HttpGet("payments")]
    [Authorize(Policy = Permissions.PaymentsView)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> GetPayments(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? status = null,
        [FromQuery] string? search = null)
    {
        PaymentStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<PaymentStatus>(status, true, out var parsed))
                return BadRequest(new ErrorResponse("Invalid payment status", 400));

            parsedStatus = parsed;
        }

        var result = await _paymentService.GetPaymentsAsync(page, pageSize, parsedStatus, search);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value ?? []);
    }

    [HttpGet("payments/{id:guid}")]
    [Authorize(Policy = Permissions.PaymentsView)]
    [ProducesResponseType(typeof(PaymentResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> GetPayment(Guid id)
    {
        var result = await _paymentService.GetPaymentAsync(id);
        if (result.IsFailure)
            return NotFound(new ErrorResponse(result.Error!, 404));

        return Ok(result.Value);
    }

    [HttpGet("virtual-accounts")]
    [Authorize(Policy = Permissions.VirtualAccountsView)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> GetVirtualAccounts([FromQuery] bool? activeOnly = null)
    {
        var result = await _paymentService.GetAllVirtualAccountsAsync(activeOnly);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        var adminId = GetUserId();
        await _adminService.LogAdminActionAsync(new LogAdminActionCommand(
            adminId, "ListVirtualAccounts", "VirtualAccount", "",
            activeOnly.HasValue ? $"Active only filter: {activeOnly}" : "All"));

        return Ok(result.Value ?? []);
    }

    // ── Audit Logs ─────────────────────────────────────────────────

    [HttpGet("audit-logs")]
    [Authorize(Policy = Permissions.AuditView)]
    [ProducesResponseType(200)]
    public async Task<IActionResult> GetAuditLogs(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? entityType = null,
        [FromQuery] string? action = null,
        [FromQuery] Guid? adminId = null,
        [FromQuery] DateTime? fromDate = null,
        [FromQuery] DateTime? toDate = null,
        [FromQuery] string? actorType = null,
        [FromQuery] string? search = null)
    {
        var result = await _adminService.GetAuditLogsAsync(page, pageSize, entityType, action, adminId, fromDate, toDate, actorType, search);
        if (result.IsFailure || result.Value is null)
            return Ok(new { items = Array.Empty<AuditLogResult>(), totalCount = 0 });

        // Get the actual total count (not just page size) for correct pagination
        var totalCount = await _adminService.CountAuditLogsAsync(entityType, action, adminId, fromDate, toDate, actorType, search);

        // Resolve actor names from the users table for display
        var logs = result.Value.ToList();
        var actorIds = logs
            .Where(l => l.AdminId != Guid.Empty)
            .Select(l => l.AdminId)
            .Distinct()
            .ToList();

        if (actorIds.Count > 0)
        {
            var users = await _userManager.Users
                .Where(u => actorIds.Contains(u.Id))
                .Select(u => new { u.Id, Name = u.FirstName + " " + u.LastName })
                .ToListAsync();

            var nameMap = users.ToDictionary(u => u.Id, u => u.Name);

            logs = logs.Select(l => l with
            {
                ActorName = nameMap.TryGetValue(l.AdminId, out var name) ? name : l.AdminId.ToString().Substring(0, 8) + "...",
                ActorType = l.ActorType ?? "Admin"
            }).ToList();
        }

        return Ok(new { items = logs, totalCount });
    }

    [HttpGet("audit-logs/consolidated")]
    [Authorize(Policy = Permissions.AuditView)]
    [ProducesResponseType(typeof(ConsolidatedAuditResult), 200)]
    public async Task<IActionResult> GetConsolidatedAuditLogs(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? source = null,
        [FromQuery] string? search = null,
        [FromQuery] DateTime? fromDate = null,
        [FromQuery] DateTime? toDate = null)
    {
        var service = HttpContext.RequestServices.GetRequiredService<ConsolidatedAuditService>();
        var result = await service.GetConsolidatedAuditAsync(page, pageSize, source, search, fromDate, toDate);
        return Ok(result);
    }

    // ── Audit Retention & Verifiable Export (§ PAYGUARD_AUDIT_TRAIL_ARCHITECTURE) ─

    /// <summary>
    /// Recomputes the SHA-256 hash chain over audit records (optionally date-scoped)
    /// and reports which records (if any) fail verification.
    /// </summary>
    [HttpGet("audit-logs/verify-chain")]
    [Authorize(Policy = Permissions.AuditView)]
    [ProducesResponseType(typeof(AuditChainVerificationResult), 200)]
    public async Task<IActionResult> VerifyAuditChain(
        [FromQuery] DateTime? fromDate = null,
        [FromQuery] DateTime? toDate = null)
    {
        var service = HttpContext.RequestServices.GetRequiredService<AuditExportService>();
        var result = await service.VerifyChainAsync(fromDate, toDate);
        await LogAsync(GetUserId(), "VerifyAuditChain", "AuditLog", "",
            $"Chain verification: {result.VerifiedRecords}/{result.TotalRecords} valid, {result.MismatchedRecords} mismatch(es)");
        return Ok(result);
    }

    /// <summary>
    /// Produces an HMAC-SHA256 signed, verifiable export of the audit trail
    /// (optionally date-scoped). The manifest hash covers the canonical JSON of the
    /// record set; the signature allows third-party verification without DB access.
    /// </summary>
    [HttpGet("audit-logs/export")]
    [Authorize(Policy = Permissions.AuditView)]
    [ProducesResponseType(typeof(AuditExportResult), 200)]
    public async Task<IActionResult> ExportAuditLogs(
        [FromQuery] DateTime? fromDate = null,
        [FromQuery] DateTime? toDate = null)
    {
        var service = HttpContext.RequestServices.GetRequiredService<AuditExportService>();
        var result = await service.ExportAsync(fromDate, toDate);
        await LogAsync(GetUserId(), "ExportAuditLogs", "AuditLog", result.ExportId,
            $"Exported {result.RecordCount} records (chain valid: {result.ChainVerification.IsValid})");
        return Ok(result);
    }

    /// <summary>
    /// Reports the configured retention window and how many audit records fall
    /// inside vs outside it (informational — records are append-only and never deleted).
    /// </summary>
    [HttpGet("audit-logs/retention")]
    [Authorize(Policy = Permissions.AuditView)]
    [ProducesResponseType(typeof(AuditRetentionResult), 200)]
    public async Task<IActionResult> GetAuditRetention()
    {
        var service = HttpContext.RequestServices.GetRequiredService<AuditExportService>();
        var result = await service.GetRetentionInfoAsync();
        return Ok(result);
    }

    /// <summary>
    /// Verifies an exported envelope's HMAC signature against its manifest hash
    /// without DB access — proves an extract was produced by this server and not tampered with.
    /// </summary>
    [HttpPost("audit-logs/export/verify")]
    [Authorize(Policy = Permissions.AuditView)]
    [ProducesResponseType(200)]
    public IActionResult VerifyAuditExport([FromBody] VerifyAuditExportRequest request)
    {
        var service = HttpContext.RequestServices.GetRequiredService<AuditExportService>();
        var isValid = service.VerifyExportSignature(request.ManifestHash, request.Signature);
        return Ok(new { isValid, message = isValid ? "Signature matches manifest hash" : "Signature does not match manifest hash — export may be tampered with or produced with a different key" });
    }

    // ── Configuration Governance (§13) ─────────────────────────────────────

    [HttpGet("config/governance")]
    [Authorize(Policy = Permissions.SystemConfigView)]
    [ProducesResponseType(typeof(IReadOnlyList<ConfigurationDetailResult>), 200)]
    public async Task<IActionResult> GetConfigurationsGovernance([FromQuery] int? tier = null)
    {
        var tierFilter = tier.HasValue ? (ConfigTier)tier.Value : (ConfigTier?)null;
        var result = await _configService.GetAllConfigurationsAsync(tierFilter);
        return Ok(result.Value ?? []);
    }

    [HttpGet("config/governance/{key}")]
    [Authorize(Policy = Permissions.SystemConfigView)]
    [ProducesResponseType(typeof(ConfigurationDetailResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> GetConfigurationGovernance(string key)
    {
        var result = await _configService.GetConfigurationAsync(key);
        if (result.IsFailure)
            return NotFound(new ErrorResponse(result.Error!, 404));
        return Ok(result.Value);
    }

    [HttpGet("config/governance/{key}/history")]
    [Authorize(Policy = Permissions.SystemConfigView)]
    [ProducesResponseType(typeof(IReadOnlyList<ConfigHistoryResult>), 200)]
    public async Task<IActionResult> GetConfigurationHistory(string key, [FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        var result = await _configService.GetConfigurationHistoryAsync(key, page, pageSize);
        return Ok(result.Value ?? []);
    }

    [HttpPut("config/governance/{key}")]
    [Authorize(Policy = Permissions.SystemConfigEdit)]
    [ProducesResponseType(typeof(ConfigurationChangeResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SetConfigurationGovernance(string key, [FromBody] SetConfigApiRequest request)
    {
        var adminId = GetUserId();
        var command = new SetConfigurationCommand(key, request.Value, request.Reason, adminId)
        {
            ExpectedVersion = request.ExpectedVersion ?? 1,
            Tier = request.Tier ?? 1,
            IsSecret = request.IsSecret ?? false
        };

        var result = await _configService.SetConfigurationAsync(command);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await _adminService.LogAdminActionAsync(new LogAdminActionCommand(
            adminId, "UpdateConfig", "SystemConfiguration", key,
            $"Set {key} = {request.Value} (reason: {request.Reason ?? "none"})"));

        return Ok(result.Value);
    }

    [HttpPost("config/governance/{key}/rollback")]
    [Authorize(Policy = Permissions.SystemConfigEdit)]
    [ProducesResponseType(typeof(ConfigurationChangeResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> RollbackConfiguration(string key, [FromBody] RollbackConfigRequest request)
    {
        var adminId = GetUserId();
        var result = await _configService.RollbackAsync(key, request.TargetVersion, adminId, request.Reason);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await _adminService.LogAdminActionAsync(new LogAdminActionCommand(
            adminId, "RollbackConfig", "SystemConfiguration", key,
            $"Rolled back {key} to version {request.TargetVersion}: {request.Reason}"));

        return Ok(result.Value);
    }

    // The policy only proves "may open the approvals queue" — the queue holds money-moving
    // transaction approvals as well as config changes, so the permission that actually authorizes
    // each request type is resolved and enforced per request by ConfigApprovalGate below.
    [HttpPost("config/approvals/{approvalId:guid}/review")]
    [Authorize(Policy = Permissions.MakerCheckerView)]
    [ProducesResponseType(typeof(ApprovalRequestResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ReviewConfigApproval(Guid approvalId, [FromBody] RejectApprovalRequest request)
    {
        var reviewerId = GetUserId();
        var approve = string.Equals(request.Reason?.Trim(), "approve", StringComparison.OrdinalIgnoreCase);

        // The request is read FIRST, because the permission required depends on what is being
        // actioned — and that holds for a rejection too: a reviewer who may only approve Sensitive
        // (Tier 2) changes must not be able to dispose of a Critical (Tier 3) one by rejecting it.
        // Approving a config change must also APPLY it, so the maker-checker preconditions are
        // checked before anything is written, and the change is applied before the approval is
        // recorded — ordering it the other way round would leave a request marked Approved whose
        // value was never written.
        var pendingResult = await _approvalService.GetRequestAsync(approvalId);
        if (pendingResult.IsFailure)
            return BadRequest(new ErrorResponse(pendingResult.Error!, 400));

        var pendingRequest = pendingResult.Value!;

        if (!Enum.TryParse<ApprovalRequestType>(pendingRequest.RequestType, ignoreCase: true, out var requestType))
            return BadRequest(new ErrorResponse(
                $"Unrecognised approval request type '{pendingRequest.RequestType}'.", 400));

        // The endpoint's policy only proves "may open the queue". Each request type maps to the
        // permission that actually authorizes it: Tier 2/Tier 3 config changes to their own tier's
        // approval right, and every money-moving approval (refunds, releases, dispute settlements)
        // to MakerChecker.Approve — which the partial ConfigApprover role deliberately does not
        // hold, so letting it see the queue does not hand it those approvals.
        var reviewerPermissions = ConfigApprovalGate.PermissionsFor(ConfigApprovalGate.RolesOf(User));
        if (!ConfigApprovalGate.CanApprove(reviewerPermissions, requestType))
        {
            var requiredPermission = ConfigApprovalGate.RequiredPermission(requestType);
            _logger.LogWarning(
                "Refused {Decision} of approval {ApprovalId} ({RequestType}) for reviewer {ReviewerId}: missing {Permission}",
                approve ? "approval" : "rejection",
                approvalId, pendingRequest.RequestType, reviewerId, requiredPermission);

            return StatusCode(StatusCodes.Status403Forbidden, new ErrorResponse(
                $"'{pendingRequest.RequestType}' requires the '{requiredPermission}' permission, " +
                "which this account does not hold.", 403));
        }

        if (!approve)
        {
            var rejectResult = await _approvalService.RejectRequestAsync(approvalId, reviewerId, request.Reason ?? "Rejected");
            if (rejectResult.IsFailure)
                return BadRequest(new ErrorResponse(rejectResult.Error!, 400));

            await _adminService.LogAdminActionAsync(new LogAdminActionCommand(
                reviewerId, "RejectConfigChange", "ApprovalRequest", approvalId.ToString(),
                $"Config change approval: {request.Reason}"));

            return Ok(rejectResult.Value);
        }

        if (!string.Equals(pendingRequest.Status, nameof(PayGuard.Admin.Domain.ApprovalStatus.Pending), StringComparison.OrdinalIgnoreCase))
            return BadRequest(new ErrorResponse($"Cannot approve a request with status '{pendingRequest.Status}'.", 400));

        if (pendingRequest.RequestedBy == reviewerId)
            return BadRequest(new ErrorResponse("A request cannot be approved by the same admin who created it.", 400));

        var configRequestType = ParseConfigChangeRequestType(requestType);
        string? appliedMessage = null;
        if (configRequestType is not null)
        {
            if (string.IsNullOrWhiteSpace(pendingRequest.ConfigKey) || pendingRequest.ProposedValue is null)
            {
                return BadRequest(new ErrorResponse(
                    "This request records no structured config intent (it predates structured config changes). " +
                    "Reject it and submit the change again so it can be applied.", 400));
            }

            var applyResult = await _configService.ApplyApprovedChangeAsync(
                pendingRequest.ConfigKey, pendingRequest.ProposedValue,
                configRequestType.Value,
                pendingRequest.RequestedBy, reviewerId, pendingRequest.Reason);

            if (applyResult.IsFailure)
            {
                _logger.LogWarning(
                    "Config change for {Key} (approval {ApprovalId}) was NOT applied: {Error}",
                    pendingRequest.ConfigKey, approvalId, applyResult.Error);
                return BadRequest(new ErrorResponse(
                    $"Change was not applied: {applyResult.Error}", 400));
            }

            appliedMessage = applyResult.Value!.Message;
        }

        var approveResult = await _approvalService.ApproveRequestAsync(approvalId, reviewerId);
        if (approveResult.IsFailure)
        {
            // The value is already written, so reporting a plain failure would be a lie — say
            // exactly what state the system is in.
            _logger.LogError(
                "Config change for {Key} was applied but approval {ApprovalId} could not be recorded: {Error}",
                pendingRequest.ConfigKey, approvalId, approveResult.Error);
            return BadRequest(new ErrorResponse(
                $"The configuration value WAS applied (version written) but recording the approval failed: " +
                $"{approveResult.Error}. Review the configuration history before retrying.", 400));
        }

        await _adminService.LogAdminActionAsync(new LogAdminActionCommand(
            reviewerId, "ApproveConfigChange",
            "ApprovalRequest", approvalId.ToString(),
            $"Config change approval: {request.Reason}" +
            (pendingRequest.ConfigKey is null ? string.Empty : $" [{pendingRequest.ConfigKey}]")));

        return Ok(approveResult.Value! with {AppliedMessage = appliedMessage});
    }

    /// <summary>Narrows a request type to a Tier 2/3 configuration change, or null for other approvals.</summary>
    private static ApprovalRequestType? ParseConfigChangeRequestType(ApprovalRequestType type)
        => type is ApprovalRequestType.ConfigChangeTier2 or ApprovalRequestType.ConfigChangeTier3
            ? type
            : null;

    // ── Admin Broadcast ────────────────────────────────────────────

    [HttpPost("notifications/broadcast")]
    [Authorize(Policy = Permissions.NotificationBroadcast)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> BroadcastNotification([FromBody] BroadcastNotificationRequest request)
    {
        var adminId = GetUserId();
        var channel = request.Channel ?? "in-app";

        var users = await _userManager.Users.ToListAsync();
        var successCount = 0;
        var failCount = 0;

        var notificationService = HttpContext.RequestServices
            .GetRequiredService<NotificationService>();

        foreach (var user in users)
        {
            try
            {
                var result = await notificationService.SendAsync(
                    new SendNotificationCommand(
                        user.Id, "admin.broadcast", channel, user.Email ?? user.Id.ToString(),
                        request.Subject, request.Body));

                if (result.IsSuccess)
                    successCount++;
                else
                    failCount++;
            }
            catch
            {
                failCount++;
            }
        }

        await LogAsync(adminId, "BroadcastNotification", "ApplicationUser", "all",
            $"Channel: {channel}, Subject: {request.Subject}, Sent: {successCount}, Failed: {failCount}");

        return Ok(new { sent = successCount, failed = failCount, channel });
    }

    // ── Rider Management ───────────────────────────────────────────

    [HttpGet("riders")]
    [Authorize(Policy = Permissions.DashboardView)]
    [ProducesResponseType(200)]
    public async Task<IActionResult> GetRiders()
    {
        try
        {
            var riders = await _escrowDb.RiderReputations
                .OrderByDescending(r => r.TotalDeliveriesCount)
                .Take(50)
                .Select(r => new
                {
                    id = r.Id,
                    phone = r.PhoneNumber,
                    totalDeliveries = r.TotalDeliveriesCount,
                    disputedDeliveries = r.DisputedDeliveriesCount,
                    lastUsed = r.LastUsedAt,
                    firstSeen = r.FirstSeenAt
                })
                .ToListAsync();

            if (riders.Count == 0)
                return Ok(new { items = Array.Empty<object>(), totalCount = 0 });

            return Ok(new { items = riders, totalCount = riders.Count });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load riders — table may not exist");
            return Ok(new { items = Array.Empty<object>(), totalCount = 0, error = ex.Message });
        }
    }

    // ── KYB Threshold Sellers ──────────────────────────────────────

    [HttpGet("kyb/threshold-sellers")]
    [Authorize(Policy = Permissions.DashboardView)]
    [ProducesResponseType(200)]
    public async Task<IActionResult> GetKybThresholdSellers()
    {
        try
        {
            var thresholdSellers = await _dashboard.GetKybThresholdSellersAsync();
            return Ok(thresholdSellers);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load KYB threshold sellers");
            return Ok(Array.Empty<object>());
        }
    }

    // ── Payment Links ───────────────────────────────────────────────

    [HttpGet("payment-links")]
    [Authorize(Policy = Permissions.PaymentsView)]
    [ProducesResponseType(200)]
    public async Task<IActionResult> GetPaymentLinks([FromQuery] int page = 1, [FromQuery] int pageSize = 50)
    {
        try
        {
            var safePageSize = Math.Clamp(pageSize, 1, 200);
            var skip = (Math.Max(page, 1) - 1) * safePageSize;

            var totalCount = await _paymentDb.PaymentLinks.CountAsync();
            var items = await _paymentDb.PaymentLinks
                .OrderByDescending(p => p.CreatedAt)
                .Skip(skip)
                .Take(safePageSize)
                .Select(p => new
                {
                    id = p.Id,
                    description = p.Description,
                    amount = p.TotalPrice,
                    currency = p.Currency,
                    status = p.Status.ToString(),
                    viewCount = p.ViewCount,
                    createdAt = p.CreatedAt,
                    expiresAt = p.ExpiresAt
                })
                .ToListAsync();

            return Ok(new { items, totalCount });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load payment links");
            return Ok(new { items = Array.Empty<object>(), totalCount = 0 });
        }
    }

    [HttpGet("payment-links/analytics")]
    [Authorize(Policy = Permissions.PaymentsView)]
    [ProducesResponseType(200)]
    public async Task<IActionResult> GetPaymentLinkAnalytics()
    {
        try
        {
            var totalLinks = await _paymentDb.PaymentLinks.CountAsync();
            var activeLinks = await _paymentDb.PaymentLinks
                .CountAsync(p => p.Status == PaymentLinkStatus.Active);
            var totalViews = await _paymentDb.PaymentLinks.SumAsync(p => (long?)p.ViewCount) ?? 0;
            var totalConversions = await _paymentDb.PaymentLinks
                .CountAsync(p => p.Status == PaymentLinkStatus.Used);
            var totalVolume = await _paymentDb.PaymentLinks
                .Where(p => p.Status == PaymentLinkStatus.Used)
                .SumAsync(p => (decimal?)p.TotalPrice) ?? 0;

            return Ok(new
            {
                totalLinks,
                activeLinks,
                totalViews,
                totalConversions,
                conversionRate = totalViews > 0 ? Math.Round((double)totalConversions / totalViews * 100, 1) : 0.0,
                totalVolume
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load payment link analytics");
            return Ok(new { totalLinks = 0, activeLinks = 0, conversionRate = 0.0, totalVolume = 0.0 });
        }
    }

    // ── Pending Approvals ──────────────────────────────────────────

    // Opening the queue needs only queue access. What can be *done* with a given request is decided
    // per request by ConfigApprovalGate, so a partial approver can see everything awaiting review
    // without being able to action the money-moving approvals that share this queue.
    [HttpGet("approvals")]
    [Authorize(Policy = Permissions.MakerCheckerView)]
    [ProducesResponseType(200)]
    public async Task<IActionResult> GetPendingApprovals([FromQuery] string? status = null)
    {
        try
        {
            var pendingStatus = string.IsNullOrWhiteSpace(status)
                ? PayGuard.Admin.Domain.ApprovalStatus.Pending
                : Enum.Parse<PayGuard.Admin.Domain.ApprovalStatus>(status, true);

            var items = await _adminService.GetPendingApprovalsAsync(pendingStatus);
            return Ok(new { items, totalCount = items.Count });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load pending approvals");
            return Ok(new { items = Array.Empty<object>(), totalCount = 0 });
        }
    }

    // ── Break-Glass Access ────────────────────────────────────────────

    [HttpPost("break-glass/activate")]
    [Authorize(Policy = Permissions.SystemConfigEdit)]
    [ProducesResponseType(typeof(BreakGlassSessionResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ActivateBreakGlass([FromBody] ActivateBreakGlassCommand command)
    {
        var adminId = GetUserId();
        var cmd = command with { RequestedBy = adminId };
        var service = HttpContext.RequestServices.GetRequiredService<BreakGlassService>();

        var result = await service.ActivateAsync(cmd);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await LogAsync(adminId, "ActivateBreakGlass", "BreakGlassAccess",
            $"{cmd.Aspect}", $"Drill={cmd.IsDrill}, Duration={cmd.DurationMinutes}min, Reason={cmd.Reason}");

        return Ok(result.Value);
    }

    [HttpPost("break-glass/{id:guid}/revoke")]
    [Authorize(Policy = Permissions.SystemConfigEdit)]
    [ProducesResponseType(typeof(BreakGlassSessionResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> RevokeBreakGlass(Guid id, [FromBody] RevokeBreakGlassCommand body)
    {
        var adminId = GetUserId();
        var service = HttpContext.RequestServices.GetRequiredService<BreakGlassService>();

        var cmd = new RevokeBreakGlassCommand(id, adminId, body.Reason);
        var result = await service.RevokeAsync(cmd);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await LogAsync(adminId, "RevokeBreakGlass", "BreakGlassAccess", id.ToString(), body.Reason);
        return Ok(result.Value);
    }

    [HttpGet("break-glass/active")]
    [Authorize(Policy = Permissions.DashboardView)]
    [ProducesResponseType(200)]
    public async Task<IActionResult> GetActiveBreakGlassSessions()
    {
        var service = HttpContext.RequestServices.GetRequiredService<BreakGlassService>();
        var result = await service.GetActiveSessionsAsync();
        return Ok(new { items = result.Value ?? [], totalCount = (result.Value ?? []).Count });
    }

    [HttpGet("break-glass/history")]
    [Authorize(Policy = Permissions.DashboardView)]
    [ProducesResponseType(200)]
    public async Task<IActionResult> GetBreakGlassHistory([FromQuery] int page = 1, [FromQuery] int pageSize = 50)
    {
        var service = HttpContext.RequestServices.GetRequiredService<BreakGlassService>();
        var result = await service.GetAllSessionsAsync(page, pageSize);
        return Ok(new { items = result.Value ?? [], totalCount = (result.Value ?? []).Count });
    }

    // ── Error Events ───────────────────────────────────────────────────

    [HttpGet("error-events")]
    [Authorize(Policy = Permissions.DashboardView)]
    [ProducesResponseType(200)]
    public async Task<IActionResult> GetErrorEvents(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? severity = null,
        [FromQuery] string? source = null,
        [FromQuery] string? category = null,
        [FromQuery] bool? unresolvedOnly = null,
        [FromQuery] DateTime? fromDate = null,
        [FromQuery] DateTime? toDate = null,
        [FromQuery] string? status = null)
    {
        var service = HttpContext.RequestServices.GetRequiredService<ErrorEventsService>();
        var result = await service.GetErrorEventsAsync(page, pageSize, severity, source, category, unresolvedOnly, fromDate, toDate, status);
        if (result.IsFailure || result.Value is null)
            return Ok(new { items = Array.Empty<ErrorEventResult>(), totalCount = 0 });
        // totalCount is the number of events matching the filters across ALL pages,
        // so the admin UI can paginate through every event (incl. Fixed/older ones).
        return Ok(new { items = result.Value.Items, totalCount = result.Value.TotalCount });
    }

    [HttpGet("error-events/{id:guid}")]
    [Authorize(Policy = Permissions.DashboardView)]
    [ProducesResponseType(typeof(ErrorEventDetailResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> GetErrorEventDetail(Guid id)
    {
        var service = HttpContext.RequestServices.GetRequiredService<ErrorEventsService>();
        var result = await service.GetErrorEventDetailAsync(id);
        if (result.IsFailure)
            return NotFound(new ErrorResponse(result.Error!, 404));
        return Ok(result.Value);
    }

    [HttpGet("error-events/trends")]
    [Authorize(Policy = Permissions.DashboardView)]
    [ProducesResponseType(typeof(ErrorTrendsResult), 200)]
    public async Task<IActionResult> GetErrorTrends([FromQuery] int days = 30)
    {
        var service = HttpContext.RequestServices.GetRequiredService<ErrorEventsService>();
        var result = await service.GetErrorTrendsAsync(days);
        return Ok(result);
    }

    /// <summary>
    /// Average time-to-fix per triage priority group (P1–P11, docs/operations/ERROR_EVENTS_TRIAGE.md),
    /// computed from FixedAt − CreatedAt over resolved events; OpenCount is the live
    /// backlog per group. Backs the dashboard "Time to Fix" widget.
    /// </summary>
    [HttpGet("error-events/time-to-fix")]
    [Authorize(Policy = Permissions.DashboardView)]
    [ProducesResponseType(200)]
    public async Task<IActionResult> GetErrorTimeToFixByGroup()
    {
        var service = HttpContext.RequestServices.GetRequiredService<ErrorEventsService>();
        var groups = await service.GetTimeToFixByGroupAsync();
        return Ok(new { groups });
    }

    /// <summary>
    /// Appends a status change to an error event (Open → Fixed). The status column is
    /// append-only: "Fixed" is recorded in the immutable store only when an admin
    /// confirms the fix, with the confirming admin's id and an optional note.
    /// </summary>
    [HttpPost("error-events/{id:guid}/status")]
    [Authorize(Policy = Permissions.SystemConfigEdit)]
    [ProducesResponseType(typeof(ErrorEventResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> SetErrorEventStatus(Guid id, [FromBody] ErrorEventStatusRequest request)
    {
        var adminId = GetUserId();
        var service = HttpContext.RequestServices.GetRequiredService<ErrorEventsService>();
        var result = await service.SetErrorStatusAsync(id, request.Status, adminId, request.Note, request.FixedAt);
        if (result.IsFailure)
        {
            var notFound = result.Error?.StartsWith("Error event", StringComparison.OrdinalIgnoreCase) ?? false;
            return notFound
                ? NotFound(new ErrorResponse(result.Error!, 404))
                : BadRequest(new ErrorResponse(result.Error!, 400));
        }

        await LogAsync(adminId, "SetErrorEventStatus", "ErrorEvent", id.ToString(),
            $"Error event status set to {request.Status}" + (string.IsNullOrWhiteSpace(request.Note) ? "" : $": {request.Note}"));
        return Ok(result.Value);
    }

    [HttpPost("error-events/{id:guid}/resolve")]
    [Authorize(Policy = Permissions.SystemConfigEdit)]
    [ProducesResponseType(typeof(ErrorEventResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> ResolveErrorEvent(Guid id, [FromQuery] DateTime? fixedAt = null)
    {
        var adminId = GetUserId();
        var service = HttpContext.RequestServices.GetRequiredService<ErrorEventsService>();
        var result = await service.ResolveErrorAsync(id, adminId, fixedAt);
        if (result.IsFailure)
            return NotFound(new ErrorResponse(result.Error!, 404));

        await LogAsync(adminId, "ResolveErrorEvent", "ErrorEvent", id.ToString(), "Error event resolved");
        return Ok(result.Value);
    }

    // ── Private Helpers ────────────────────────────────────────────

    private async Task UpdateUserKycAfterReview(Guid userId, KYCStatus status)
    {
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
            return;

        user.KYCStatus = status;
        user.TrustScore = status switch
        {
            KYCStatus.Verified => Math.Min(user.TrustScore + 10, 100),
            KYCStatus.Rejected => Math.Max(user.TrustScore - 10, 0),
            _ => user.TrustScore
        };

        await _userManager.UpdateAsync(user);
    }

    private async Task LogAsync(Guid adminId, string action, string entityType, string entityId, string? details = null) =>
        await _adminService.LogAdminActionAsync(new LogAdminActionCommand(
            adminId, action, entityType, entityId, details));

    private async Task<IReadOnlyList<PayGuard.Escrow.Application.TransactionDetailResult>> EnrichWithUserNames(
        IReadOnlyList<PayGuard.Escrow.Application.TransactionDetailResult> items)
    {
        if (items is null || items.Count == 0) return items ?? [];

        var userIds = items
            .SelectMany(t => new[] { t.BuyerId, t.SellerId })
            .Distinct()
            .ToList();

        if (userIds.Count == 0) return items;

        var users = await _userManager.Users
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FirstName, u.LastName, u.Email, u.PhoneNumber })
            .ToListAsync();

        var userMap = users.ToDictionary(u => u.Id);
        var enriched = new List<PayGuard.Escrow.Application.TransactionDetailResult>(items.Count);

        foreach (var t in items)
        {
            var buyer = userMap.GetValueOrDefault(t.BuyerId);
            var seller = userMap.GetValueOrDefault(t.SellerId);
            enriched.Add(t with
            {
                BuyerName = BuildDisplayName(buyer?.FirstName, buyer?.LastName, buyer?.Email, t.BuyerId),
                SellerName = BuildDisplayName(seller?.FirstName, seller?.LastName, seller?.Email, t.SellerId),
                BuyerPhone = buyer?.PhoneNumber,
                SellerPhone = seller?.PhoneNumber
            });
        }

        return enriched;
    }

    private static string BuildDisplayName(string? firstName, string? lastName, string? email, Guid userId)
    {
        var fullName = $"{firstName ?? ""} {lastName ?? ""}".Trim();
        return !string.IsNullOrWhiteSpace(fullName) ? fullName : email ?? userId.ToString()[..8] + "...";
    }

    private static AdminUserDto MapUser(ApplicationUser user, IReadOnlyList<string> roles) => new(
        user.Id,
        user.Email ?? string.Empty,
        user.PhoneNumber,
        user.FirstName,
        user.LastName,
        // Effective status (BVN + payout bank account ⇒ Verified) — single source of
        // truth on ApplicationUser.EffectiveKycStatus, shared with /auth/profile and
        // /kyc/verification-status so ops never sees a stale "Incomplete" for an
        // actually-verified user. Never demotes an admin-set status.
        user.EffectiveKycStatus.ToString(),
        user.TrustScore,
        user.EmailVerified,
        user.PhoneVerified,
        user.LockoutEnabled && user.LockoutEnd is not null && user.LockoutEnd > DateTimeOffset.UtcNow,
        user.CreatedAt,
        user.LastLoginAt,
        roles,
        NinVerified: user.NinVerified,
        BvnVerified: user.BvnVerified,
        FaceMatched: user.FaceMatched,
        NinVerifiedOptimized: user.NinVerifiedOptimized,
        BvnVerifiedOptimized: user.BvnVerifiedOptimized,
        EscrowId: user.EscrowIdentityId,
        CredentialVersion: user.CredentialVersion,
        BuyerTrustScore: user.BuyerTrustScore);
}
