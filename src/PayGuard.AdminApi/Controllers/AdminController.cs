using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayGuard.Admin.Application;
using PayGuard.Admin.Infrastructure;
using PayGuard.AdminApi.Authorization;
using PayGuard.AdminApi.Infrastructure;
using PayGuard.Dispute.Application;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Infrastructure;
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
using PayGuard.Wallet.Application;
using PayGuard.Wallet.Infrastructure;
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
    private readonly DashboardService _dashboard;
    private readonly EscrowService _escrowService;
    private readonly KYCService _kycService;
    private readonly DisputeService _disputeService;
    private readonly PaymentService _paymentService;
    private readonly WalletService _walletService;
    private readonly RedisTokenBlacklistService _tokenBlacklist;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<IdentityRole<Guid>> _roleManager;

    public AdminController(
        AdminService adminService,
        DashboardService dashboard,
        EscrowService escrowService,
        KYCService kycService,
        DisputeService disputeService,
        PaymentService paymentService,
        WalletService walletService,
        RedisTokenBlacklistService tokenBlacklist,
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole<Guid>> roleManager)
    {
        _adminService = adminService;
        _dashboard = dashboard;
        _escrowService = escrowService;
        _kycService = kycService;
        _disputeService = disputeService;
        _paymentService = paymentService;
        _walletService = walletService;
        _tokenBlacklist = tokenBlacklist;
        _userManager = userManager;
        _roleManager = roleManager;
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

    // ── User Management ────────────────────────────────────────────

    [HttpGet("users")]
    [Authorize(Policy = Permissions.UsersView)]
    [ProducesResponseType(typeof(AdminPagedResponse<AdminUserDto>), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> GetUsers(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? search = null)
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
                u.LastName.Contains(normalizedSearch));
        }

        var total = await query.CountAsync();
        var users = await query.Skip(skip).Take(safePageSize).ToListAsync();
        var items = new List<AdminUserDto>();

        foreach (var user in users)
            items.Add(MapUser(user, (await _userManager.GetRolesAsync(user)).ToList()));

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
        if (!Enum.TryParse<UserRole>(request.Role, true, out var role))
            return BadRequest(new ErrorResponse("Invalid role", 400));

        var roleName = role.ToString();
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
        TransactionStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<TransactionStatus>(status, true, out var parsed))
                return BadRequest(new ErrorResponse("Invalid transaction status", 400));

            parsedStatus = parsed;
        }

        var result = await _escrowService.GetAllTransactionsAsync(page, pageSize, parsedStatus, search);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value ?? []);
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

        return Ok(result.Value);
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
        if (detail.IsSuccess && detail.Value is not null && detail.Value.Status == TransactionStatus.Refunded.ToString())
            await _walletService.CreditAsync(new CreditWalletCommand(
                detail.Value.BuyerId,
                detail.Value.Amount,
                detail.Value.Currency,
                $"ADM-CNL-{detail.Value.Reference}",
                $"Admin cancelled transaction {detail.Value.Reference}: {request.Reason}"));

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
        if (detail.IsSuccess && detail.Value is not null)
            await _walletService.CreditAsync(new CreditWalletCommand(
                detail.Value.BuyerId,
                detail.Value.Amount,
                detail.Value.Currency,
                $"ADM-RFD-{detail.Value.Reference}",
                $"Admin refunded transaction {detail.Value.Reference}: {request.Reason}"));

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
        if (detail.IsSuccess && detail.Value is not null)
            await _walletService.CreditAsync(new CreditWalletCommand(
                detail.Value.SellerId,
                detail.Value.Amount,
                detail.Value.Currency,
                $"ADM-RLS-{detail.Value.Reference}",
                $"Admin released transaction {detail.Value.Reference}: {request.SettlementRef}"));

        await LogAsync(GetUserId(), "ReleaseTransactionFunds", "Transaction", id.ToString(), request.SettlementRef);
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
            new ResolveDisputeCommand(disputeId, adminId, "Released to seller", $"Settlement reference: {request.SettlementRef}"));

        if (disputeResult.IsFailure)
            return BadRequest(new ErrorResponse(disputeResult.Error!, 400));

        var detail = await _escrowService.GetTransactionAsync(id);
        if (detail.IsSuccess && detail.Value is not null)
            await _walletService.CreditAsync(new CreditWalletCommand(
                detail.Value.SellerId,
                detail.Value.Amount,
                detail.Value.Currency,
                $"ADM-DSR-{detail.Value.Reference}",
                $"Admin resolved dispute {disputeId} for seller on transaction {detail.Value.Reference}"));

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
            new ResolveDisputeCommand(disputeId, adminId, "Refunded to buyer", request.Reason));

        if (disputeResult.IsFailure)
            return BadRequest(new ErrorResponse(disputeResult.Error!, 400));

        var detail = await _escrowService.GetTransactionAsync(id);
        if (detail.IsSuccess && detail.Value is not null)
            await _walletService.CreditAsync(new CreditWalletCommand(
                detail.Value.BuyerId,
                detail.Value.Amount,
                detail.Value.Currency,
                $"ADM-DBR-{detail.Value.Reference}",
                $"Admin resolved dispute {disputeId} for buyer on transaction {detail.Value.Reference}"));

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

    // ── Disputes ───────────────────────────────────────────────────

    [HttpGet("disputes/pending")]
    [Authorize(Policy = Permissions.DisputesView)]
    [ProducesResponseType(typeof(IReadOnlyList<DisputeResult>), 200)]
    public async Task<IActionResult> GetPendingDisputes()
    {
        var open = await _disputeService.GetDisputesByStatusAsync(DisputeStatus.Open);
        var underReview = await _disputeService.GetDisputesByStatusAsync(DisputeStatus.UnderReview);
        var all = new List<DisputeResult>();

        if (open.IsSuccess && open.Value is not null) all.AddRange(open.Value);
        if (underReview.IsSuccess && underReview.Value is not null) all.AddRange(underReview.Value);

        return Ok(all.OrderByDescending(d => d.CreatedAt).ToList());
    }

    [HttpGet("disputes/{id:guid}")]
    [Authorize(Policy = Permissions.DisputesView)]
    [ProducesResponseType(typeof(DisputeResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> GetDispute(Guid id)
    {
        var result = await _disputeService.GetDisputeAsync(id);
        if (result.IsFailure)
            return NotFound(new ErrorResponse(result.Error!, 404));

        return Ok(result.Value);
    }

    [HttpPost("disputes/{id:guid}/escalate")]
    [Authorize(Policy = Permissions.DisputesEscalate)]
    [ProducesResponseType(typeof(DisputeResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> EscalateDispute(Guid id, [FromBody] EscalateDisputeRequest request)
    {
        var adminId = GetUserId();
        var result = await _disputeService.EscalateDisputeAsync(new EscalateDisputeCommand(id, adminId, request.Notes));
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await LogAsync(adminId, "EscalateDispute", "Dispute", id.ToString(), request.Notes);
        return Ok(result.Value);
    }

    [HttpPost("disputes/{id:guid}/resolve")]
    [Authorize(Policy = Permissions.DisputesResolve)]
    [ProducesResponseType(typeof(DisputeResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ResolveDispute(Guid id, [FromBody] ResolveDisputeRequest request)
    {
        var adminId = GetUserId();
        var result = await _disputeService.ResolveDisputeAsync(new ResolveDisputeCommand(
            id, adminId, request.Resolution, request.AdminNotes));

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await LogAsync(adminId, "ResolveDispute", "Dispute", id.ToString(), request.Resolution);
        return Ok(result.Value);
    }

    [HttpPost("disputes/{id:guid}/dismiss")]
    [Authorize(Policy = Permissions.DisputesDismiss)]
    [ProducesResponseType(typeof(DisputeResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> DismissDispute(Guid id, [FromBody] DismissDisputeRequest request)
    {
        var adminId = GetUserId();
        var result = await _disputeService.DismissDisputeAsync(new DismissDisputeCommand(
            id, adminId, request.Reason, request.AdminNotes));

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await LogAsync(adminId, "DismissDispute", "Dispute", id.ToString(), request.Reason);
        return Ok(result.Value);
    }

    // ── Payments ───────────────────────────────────────────────────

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
        [FromQuery] DateTime? toDate = null)
    {
        var result = await _adminService.GetAuditLogsAsync(page, pageSize, entityType, action, adminId, fromDate, toDate);
        return Ok(result.Value ?? []);
    }

    // ── Configuration ──────────────────────────────────────────────

    [HttpGet("config")]
    [Authorize(Policy = Permissions.ConfigView)]
    [ProducesResponseType(200)]
    public async Task<IActionResult> GetConfigurations()
    {
        var result = await _adminService.GetAllConfigurationsAsync();
        return Ok(result.Value ?? []);
    }

    [HttpGet("config/{key}")]
    [Authorize(Policy = Permissions.ConfigView)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> GetConfiguration(string key)
    {
        var result = await _adminService.GetConfigurationAsync(key);

        if (result.IsFailure)
            return NotFound(new ErrorResponse(result.Error!, 404));

        return Ok(result.Value);
    }

    [HttpPut("config/{key}")]
    [Authorize(Policy = Permissions.ConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SetConfiguration(string key, [FromBody] SetConfigRequest request)
    {
        var adminId = GetUserId();
        var command = new SetConfigurationCommand(key, request.Value, request.Description, adminId);
        var result = await _adminService.SetConfigurationAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await _adminService.LogAdminActionAsync(new LogAdminActionCommand(
            adminId, "UpdateConfig", "SystemConfiguration", key, $"Set {key} = {request.Value}"));

        return Ok(result.Value);
    }

    // ── Wallet Management ──────────────────────────────────────────

    [HttpPost("wallet/{userId:guid}/freeze")]
    [Authorize(Policy = Permissions.WalletFreeze)]
    [ProducesResponseType(typeof(WalletResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> FreezeWallet(Guid userId, [FromBody] FreezeWalletRequest request)
    {
        var result = await _walletService.FreezeWalletAsync(userId);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await LogAsync(GetUserId(), "FreezeWallet", "Wallet", userId.ToString(), request.Reason);
        return Ok(result.Value);
    }

    [HttpPost("wallet/{userId:guid}/unfreeze")]
    [Authorize(Policy = Permissions.WalletUnfreeze)]
    [ProducesResponseType(typeof(WalletResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> UnfreezeWallet(Guid userId, [FromBody] UnfreezeWalletRequest request)
    {
        var result = await _walletService.UnfreezeWalletAsync(userId);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await LogAsync(GetUserId(), "UnfreezeWallet", "Wallet", userId.ToString(), request.Reason);
        return Ok(result.Value);
    }

    [HttpPost("wallet/{userId:guid}/close")]
    [Authorize(Policy = Permissions.WalletClose)]
    [ProducesResponseType(typeof(WalletResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> CloseWallet(Guid userId, [FromBody] CloseWalletRequest request)
    {
        var result = await _walletService.CloseWalletAsync(userId);
        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await LogAsync(GetUserId(), "CloseWallet", "Wallet", userId.ToString(), request.Reason);
        return Ok(result.Value);
    }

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

    private static AdminUserDto MapUser(ApplicationUser user, IReadOnlyList<string> roles) => new(
        user.Id,
        user.Email ?? string.Empty,
        user.PhoneNumber,
        user.FirstName,
        user.LastName,
        user.KYCStatus.ToString(),
        user.TrustScore,
        user.EmailVerified,
        user.PhoneVerified,
        user.LockoutEnabled && user.LockoutEnd is not null && user.LockoutEnd > DateTimeOffset.UtcNow,
        user.CreatedAt,
        user.LastLoginAt,
        roles);
}
