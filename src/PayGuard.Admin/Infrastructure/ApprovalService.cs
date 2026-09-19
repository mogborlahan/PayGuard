using Microsoft.Extensions.Logging;
using PayGuard.Admin.Application;
using PayGuard.Admin.Domain;
using PayGuard.Shared.Extensions;

namespace PayGuard.Admin.Infrastructure;

/// <summary>
/// Service for managing the maker-checker approval workflow (§9.2).
/// When an admin action exceeds the configured threshold, a second,
/// distinct admin must approve before the action takes effect.
/// </summary>
public class ApprovalService
{
    private readonly AdminRepository _repository;
    private readonly ILogger<ApprovalService> _logger;

    public ApprovalService(AdminRepository repository, ILogger<ApprovalService> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    /// <summary>
    /// Checks whether the given action requires maker-checker approval.
    /// Returns null if no approval needed (action can proceed immediately).
    /// Returns the pending ApprovalRequest if approval is needed and has been requested.
    /// </summary>
    public async Task<Result<ApprovalCheckResult>> CheckRequiresApprovalAsync(
        Guid transactionId,
        decimal amount,
        ApprovalRequestType requestType,
        Guid adminId,
        string? reason = null)
    {
        // 1. Get the configured threshold
        var thresholdKobo = await _repository.GetMakerCheckerThresholdKoboAsync();

        // 2. If threshold is 0, all actions require approval (safe default)
        // If amount is below threshold, no approval needed
        if (thresholdKobo > 0 && amount <= thresholdKobo)
        {
            return Result.Success(new ApprovalCheckResult(
                RequiresApproval: false,
                ApprovalRequest: null,
                Message: "Amount is below maker-checker threshold. No approval required."));
        }

        // 3. Check if there's already a pending approval for this transaction/type
        var existing = await _repository.GetPendingApprovalForTransactionAsync(transactionId, requestType);
        if (existing is not null)
        {
            return Result.Success(new ApprovalCheckResult(
                RequiresApproval: true,
                ApprovalRequest: existing,
                Message: $"Approval request is pending (created by admin {existing.RequestedBy}). Awaiting second admin review."));
        }

        // 4. Create a new approval request
        var request = new ApprovalRequest(requestType, transactionId, amount, adminId, reason);
        await _repository.AddApprovalRequestAsync(request);

        _logger.LogInformation(
            "Maker-checker approval request {RequestId} created: type={RequestType}, txn={TxnId}, amount={Amount}, maker={AdminId}",
            request.Id, requestType, transactionId, amount, adminId);

        return Result.Success(new ApprovalCheckResult(
            RequiresApproval: true,
            ApprovalRequest: request,
            Message: "This action exceeds the maker-checker threshold and requires approval from another admin."));
    }

    /// <summary>
    /// Lists all pending approval requests.
    /// </summary>
    public async Task<Result<IReadOnlyList<ApprovalRequestResult>>> GetPendingApprovalsAsync(int page = 1, int pageSize = 50)
    {
        var skip = (Math.Max(page, 1) - 1) * Math.Clamp(pageSize, 1, 200);
        var requests = await _repository.GetPendingApprovalRequestsAsync(skip, Math.Clamp(pageSize, 1, 200));
        return Result.Success<IReadOnlyList<ApprovalRequestResult>>(
            requests.Select(MapRequest).ToList());
    }

    /// <summary>
    /// Gets the count of pending approval requests.
    /// </summary>
    public async Task<int> GetPendingApprovalCountAsync()
    {
        return await _repository.GetPendingApprovalCountAsync();
    }

    /// <summary>
    /// Gets a single approval request, regardless of status.
    /// </summary>
    public async Task<Result<ApprovalRequestResult>> GetRequestAsync(Guid approvalId)
    {
        var request = await _repository.GetApprovalRequestByIdAsync(approvalId);
        return request is null
            ? Result.Failure<ApprovalRequestResult>("Approval request not found.")
            : Result.Success(MapRequest(request));
    }

    /// <summary>
    /// Approves a pending approval request (checker action).
    /// The checker must be a different admin than the maker.
    /// </summary>
    public async Task<Result<ApprovalRequestResult>> ApproveRequestAsync(Guid approvalId, Guid reviewerId)
    {
        var request = await _repository.GetApprovalRequestByIdAsync(approvalId);
        if (request is null)
            return Result.Failure<ApprovalRequestResult>("Approval request not found.");

        var result = request.Approve(reviewerId);
        if (result.IsFailure)
            return Result.Failure<ApprovalRequestResult>(result.Error!);

        await _repository.UpdateApprovalRequestAsync(request);

        _logger.LogInformation(
            "Maker-checker request {RequestId} approved by {ReviewerId} (maker was {MakerId})",
            approvalId, reviewerId, request.RequestedBy);

        return Result.Success(MapRequest(request));
    }

    /// <summary>
    /// Rejects a pending approval request (checker action).
    /// </summary>
    public async Task<Result<ApprovalRequestResult>> RejectRequestAsync(Guid approvalId, Guid reviewerId, string rejectionReason)
    {
        var request = await _repository.GetApprovalRequestByIdAsync(approvalId);
        if (request is null)
            return Result.Failure<ApprovalRequestResult>("Approval request not found.");

        var result = request.Reject(reviewerId, rejectionReason);
        if (result.IsFailure)
            return Result.Failure<ApprovalRequestResult>(result.Error!);

        await _repository.UpdateApprovalRequestAsync(request);

        _logger.LogWarning(
            "Maker-checker request {RequestId} rejected by {ReviewerId}: {Reason}",
            approvalId, reviewerId, rejectionReason);

        return Result.Success(MapRequest(request));
    }

    /// <summary>
    /// Checks whether a config change requires maker-checker approval.
    /// Tier 2/3 config changes always require approval (no threshold check).
    /// </summary>
    public async Task<Result<ApprovalCheckResult>> CheckRequiresConfigChangeApprovalAsync(
        string configKey,
        string proposedValue,
        ApprovalRequestType requestType,
        Guid adminId,
        string reason)
    {
        // Tier 2/3 config changes always require approval — no threshold check
        // Check if there's already a pending change for this key
        var existing = await _repository.GetPendingConfigChangeApprovalAsync(configKey);
        if (existing is not null)
        {
            return Result.Success(new ApprovalCheckResult(
                RequiresApproval: true,
                ApprovalRequest: existing,
                Message: $"A config change for '{configKey}' is already pending approval (created by admin {existing.RequestedBy}). Awaiting second admin review."));
        }

        // Config changes aren't tied to a transaction, so TransactionId is null and Amount is 0.
        // The key and proposed value are stored structurally (so the change can be applied on
        // approval); `reason` keeps the human-readable form the admin UI already displays.
        var request = new ApprovalRequest(requestType, null, 0, adminId,
            $"[{configKey}] {proposedValue} — {reason}", configKey, proposedValue);
        await _repository.AddApprovalRequestAsync(request);

        _logger.LogInformation(
            "Maker-checker approval request {RequestId} created: type={RequestType}, config={ConfigKey}, maker={AdminId}",
            request.Id, requestType, configKey, adminId);

        return Result.Success(new ApprovalCheckResult(
            RequiresApproval: true,
            ApprovalRequest: request,
            Message: $"This config change for '{configKey}' is Tier {GetTierFromRequestType(requestType)} and requires approval from another SuperAdmin."));
    }

    private static int GetTierFromRequestType(ApprovalRequestType type) => type switch
    {
        ApprovalRequestType.ConfigChangeTier2 => 2,
        ApprovalRequestType.ConfigChangeTier3 => 3,
        _ => 2
    };

    private static ApprovalRequestResult MapRequest(ApprovalRequest r) => new(
        r.Id,
        r.RequestType.ToString(),
        r.TransactionId,
        r.Amount,
        r.RequestedBy,
        r.Status.ToString(),
        r.ReviewedBy,
        r.ReviewedAt,
        r.Reason,
        r.RejectionReason,
        r.CreatedAt,
        r.ConfigKey,
        r.ProposedValue);
}

/// <summary>
/// Result of checking whether an action requires maker-checker approval.
/// </summary>
public record ApprovalCheckResult(
    bool RequiresApproval,
    ApprovalRequest? ApprovalRequest,
    string Message);
