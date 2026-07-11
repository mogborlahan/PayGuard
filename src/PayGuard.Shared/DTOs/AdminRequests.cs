using System.ComponentModel.DataAnnotations;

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
    IReadOnlyList<string> Roles);

public record SetUserRoleRequest(
    [Required] string Role);

public record UpdateUserKycStatusRequest(
    [Required] string Status);

public record UpdateUserTrustScoreRequest(
    [Range(0, 100, ErrorMessage = "Trust score must be between 0 and 100")] decimal TrustScore);

public record RefundTransactionRequest(
    [Required, StringLength(1000)] string Reason);

public record ResolveSellerRequest(
    [Required, StringLength(200)] string SettlementRef);

public record ResolveBuyerRequest(
    [Required, StringLength(1000)] string Reason);

public record EscalateDisputeRequest(
    [StringLength(2000)] string? Notes);

public record SetConfigRequest(
    [Required, StringLength(5000)] string Value,
    [StringLength(500)] string? Description);

public record DisableUserRequest(
    [StringLength(1000)] string? Reason);

public record SetNotificationPreferenceRequest(
    [Required, StringLength(100)] string EventType,
    [Required, StringLength(20)] string Channel,
    [Required] bool IsEnabled);

public record RegisterDeviceTokenRequest(
    [Required, StringLength(512)] string Token,
    [Required, StringLength(20)] string Platform);

public record FreezeWalletRequest(
    [StringLength(1000)] string? Reason);

public record UnfreezeWalletRequest(
    [StringLength(1000)] string? Reason);

public record CloseWalletRequest(
    [StringLength(1000)] string? Reason);

public record BroadcastNotificationRequest(
    [Required, StringLength(500)] string Subject,
    [Required, StringLength(5000)] string Body,
    [StringLength(20)] string? Channel);
