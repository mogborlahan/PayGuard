using System.ComponentModel.DataAnnotations;
using PayGuard.Shared.Enums;

namespace PayGuard.Shared.DTOs;

public record AdminPagedResponse<T>(int Page, int PageSize, long TotalCount, IReadOnlyList<T> Items);

public record AdminUserDto(
    Guid Id,
    string Email,
    string? PhoneNumber,
    string FirstName,
    string LastName,
    string KYCStatus,
    decimal TrustScore,
    bool EmailVerified,
    bool PhoneVerified,
    bool IsDisabled,
    DateTime CreatedAt,
    DateTime? LastLoginAt,
    IReadOnlyList<string> Roles,
    bool? NinVerified = null,
    bool? BvnVerified = null,
    bool? FaceMatched = null,
    bool? NinVerifiedOptimized = null,
    bool? BvnVerifiedOptimized = null,
    string? EscrowId = null,
    int CredentialVersion = 1,
    decimal? BuyerTrustScore = null);

public record SetUserRoleRequest(
    [Required] string Role);

/// <summary>Admin force-revoke of a specific user session. Reason is optional and stored in the audit trail.</summary>
public record RevokeUserSessionRequest(string? Reason = null);

public record UpdateUserKycStatusRequest(
    [Required] string Status);

public record UpdateUserTrustScoreRequest(
    [Range(0, 100, ErrorMessage = "Trust score must be between 0 and 100")] decimal TrustScore);

public record RefundTransactionRequest(
    [Required, StringLength(1000)] string Reason);

public record ResolveSellerRequest(
    [Required, StringLength(200)] string SettlementRef,
    [Required] DisputeSeverity Severity = DisputeSeverity.ItemNotAsDescribed,
    [Required] FaultParty FaultParty = FaultParty.BuyerRemorse);

public record ResolveBuyerRequest(
    [Required, StringLength(1000)] string Reason,
    [Required] DisputeSeverity Severity = DisputeSeverity.NonDeliveryConfirmed,
    [Required] FaultParty FaultParty = FaultParty.SellerFault);

public record EscalateDisputeRequest(
    [StringLength(2000)] string? Notes);

public record SetConfigRequest(
    [Required, StringLength(5000)] string Value,
    [StringLength(500)] string? Description,
    int? ExpectedVersion = null);

public record DisableUserRequest(
    [StringLength(1000)] string? Reason);

/// <summary>
/// SuperAdmin-only destructive action (Users.Delete). Reason is optional but
/// strongly recommended — it lands in the audit log alongside the deletion.
/// </summary>
public record DeleteUserRequest(
    [StringLength(1000)] string? Reason = null);

public record SetNotificationPreferenceRequest(
    [Required, StringLength(100)] string EventType,
    [Required, StringLength(20)] string Channel,
    [Required] bool IsEnabled);

public record RegisterDeviceTokenRequest(
    [Required, StringLength(512)] string Token,
    [Required, StringLength(20)] string Platform);

public record BroadcastNotificationRequest(
    [Required, StringLength(500)] string Subject,
    [Required, StringLength(5000)] string Body,
    [StringLength(20)] string? Channel);

public record CreateUserRequest(
    [Required, EmailAddress, StringLength(200)] string Email,
    [Required, StringLength(100, MinimumLength = 6)] string Password,
    [Required, StringLength(100)] string FirstName,
    [Required, StringLength(100)] string LastName,
    [Phone, StringLength(20)] string? PhoneNumber,
    [StringLength(50)] string? Role);

public record InitiateReturnAdminRequest(
    Guid TransactionId,
    [Required] string FaultParty,
    [Required] string CostResponsibility,
    [Required] DateTime ReturnDeadline);

public record BatchTransactionIdsRequest(
    [Required, MinLength(1)] IReadOnlyList<Guid> TransactionIds);

public record SetKybVerifiedRequest(
    bool Verified,
    [StringLength(1000)] string? Reason = null);

public record InviteAdminRequest(
    [Required, EmailAddress, StringLength(200)] string Email,
    [Required, StringLength(50)] string Role);

/// <summary>
/// Appends a status change to an error event. "Fixed" may only be set when the
/// error's fix has been confirmed — the authenticated admin is recorded as the
/// confirmer, and the change is appended to the immutable store.
/// <para><paramref name="FixedAt"/> optionally records when the fix actually landed
/// (defaults to the resolution moment); supplying it makes time-to-fix
/// (<c>FixedAt − CreatedAt</c>) accurate for batch-triaged backlogs.</para>
/// </summary>
public record ErrorEventStatusRequest(
    [Required, RegularExpression(@"^(Open|Fixed)$", ErrorMessage = "Status must be Open or Fixed")] string Status,
    [StringLength(500)] string? Note = null,
    DateTime? FixedAt = null);
