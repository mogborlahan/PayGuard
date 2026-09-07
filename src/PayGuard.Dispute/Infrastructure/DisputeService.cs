using Microsoft.Extensions.Logging;
using PayGuard.Dispute.Application;
using PayGuard.Dispute.Domain;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.Enums;

namespace PayGuard.Dispute.Infrastructure;

using Dispute = PayGuard.Dispute.Domain.Dispute;

public class DisputeService
{
    private readonly DisputeRepository _repository;
    private readonly NotificationService _notificationService;
    private readonly IDistributedLockService _lockService;
    private readonly IModerationService? _moderationService;
    private readonly ILogger<DisputeService> _logger;

    private static string LockKey(Guid disputeId) => $"dispute:{disputeId:N}";
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Legacy constructor kept for test proxies that supply the original parameter list
    /// (no moderation service wired in).
    /// </summary>
    public DisputeService(
        DisputeRepository repository,
        NotificationService notificationService,
        IDistributedLockService lockService,
        ILogger<DisputeService> logger)
        : this(repository, notificationService, lockService, null, logger)
    {
    }

    /// <summary>
    /// DI constructor. When a moderation service is registered, messages and evidence are
    /// screened before they are accepted (spec §13).
    /// </summary>
    public DisputeService(
        DisputeRepository repository,
        NotificationService notificationService,
        IDistributedLockService lockService,
        IModerationService? moderationService,
        ILogger<DisputeService> logger)
    {
        _repository = repository;
        _notificationService = notificationService;
        _lockService = lockService;
        _moderationService = moderationService;
        _logger = logger;
    }

    public async Task<Result<DisputeResult>> OpenDisputeAsync(OpenDisputeCommand command)
    {
        var existing = await _repository.GetByTransactionAsync(command.TransactionId);
        if (existing.Any(d => d.Status == DisputeStatus.Open || d.Status == DisputeStatus.UnderReview))
            return Result.Failure<DisputeResult>("An active dispute already exists for this transaction");

        // When the escrow module opened the dispute first it stamps the id on the
        // transaction; reuse it so transaction.DisputeId points at this record
        // (admin resolution + seller/mobile dispute lists depend on that link).
        var dispute = command.DisputeId.HasValue
            ? new Dispute(command.DisputeId.Value, command.TransactionId, command.OpenedBy, command.Reason)
            : new Dispute(command.TransactionId, command.OpenedBy, command.Reason);
        await _repository.AddAsync(dispute);

        await NotifyAsync(command.OpenedBy, "dispute.opened",
            "Dispute Opened",
            "Your dispute has been opened and is awaiting review.");

        return Result.Success(Map(dispute));
    }

    public async Task<Result<DisputeResult>> GetDisputeAsync(Guid id)
    {
        var dispute = await _repository.GetByIdAsync(id);
        if (dispute is null)
            return Result.Failure<DisputeResult>("Dispute not found");

        return Result.Success(Map(dispute));
    }

    public async Task<Result<IReadOnlyList<DisputeResult>>> GetDisputesByUserAsync(Guid userId)
    {
        var disputes = await _repository.GetByUserAsync(userId);
        return Result.Success<IReadOnlyList<DisputeResult>>(
            disputes.Select(Map).ToList());
    }

    public async Task<Result<IReadOnlyList<DisputeResult>>> GetDisputesByTransactionAsync(Guid transactionId)
    {
        var disputes = await _repository.GetByTransactionAsync(transactionId);
        return Result.Success<IReadOnlyList<DisputeResult>>(
            disputes.Select(Map).ToList());
    }

    /// <summary>
    /// Returns disputes for any of the given transactions. Used by the dispute list
    /// endpoint so a seller sees buyer-opened disputes on their transactions, not
    /// just disputes they opened themselves.
    /// </summary>
    public async Task<Result<IReadOnlyList<DisputeResult>>> GetDisputesByTransactionsAsync(IReadOnlyList<Guid> transactionIds)
    {
        var disputes = await _repository.GetByTransactionIdsAsync(transactionIds);
        return Result.Success<IReadOnlyList<DisputeResult>>(
            disputes.Select(Map).ToList());
    }

    public async Task<Result<IReadOnlyList<DisputeResult>>> GetDisputesByStatusAsync(DisputeStatus status)
    {
        var disputes = await _repository.GetByStatusAsync(status);
        return Result.Success<IReadOnlyList<DisputeResult>>(
            disputes.Select(Map).ToList());
    }

    public async Task<Result<DisputeEvidenceResult>> AddEvidenceAsync(AddEvidenceCommand command)
    {
        return await WithLock(command.DisputeId, async () =>
        {
            var dispute = await _repository.GetByIdAsync(command.DisputeId);
        if (dispute is null)
            return Result.Failure<DisputeEvidenceResult>("Dispute not found");

        if (dispute.Status != DisputeStatus.Open && dispute.Status != DisputeStatus.UnderReview)
            return Result.Failure<DisputeEvidenceResult>("Cannot add evidence to a dispute that is not under review");

        if (dispute.EvidenceDeadline.HasValue && DateTime.UtcNow > dispute.EvidenceDeadline.Value)
            return Result.Failure<DisputeEvidenceResult>("The evidence window for this dispute has closed");

            dispute.AddEvidence(command.UploadedBy, command.FileUrl, command.Description, command.FileHash);
            await _repository.UpdateAsync(dispute);

            var evidence = dispute.Evidence.Last();
            return Result.Success(new DisputeEvidenceResult(
                evidence.Id, evidence.UploadedBy, evidence.FileUrl, evidence.Description, evidence.CreatedAt, evidence.FileHash));
        });
    }

    /// <summary>All evidence submitted on a dispute, oldest first (spec §11.3 evidence list).</summary>
    public async Task<Result<IReadOnlyList<DisputeEvidenceResult>>> GetEvidenceAsync(Guid disputeId)
    {
        var dispute = await _repository.GetByIdAsync(disputeId);
        if (dispute is null)
            return Result.Failure<IReadOnlyList<DisputeEvidenceResult>>("Dispute not found");

        var items = dispute.Evidence
            .OrderBy(e => e.CreatedAt)
            .Select(e => new DisputeEvidenceResult(
                e.Id, e.UploadedBy, e.FileUrl, e.Description, e.CreatedAt, e.FileHash))
            .ToList();
        return Result.Success<IReadOnlyList<DisputeEvidenceResult>>(items);
    }

    /// <summary>A single evidence item on a dispute (spec §11.3 get-by-id).</summary>
    public async Task<Result<DisputeEvidenceResult>> GetEvidenceByIdAsync(Guid disputeId, Guid evidenceId)
    {
        var dispute = await _repository.GetByIdAsync(disputeId);
        if (dispute is null)
            return Result.Failure<DisputeEvidenceResult>("Dispute not found");

        var evidence = dispute.Evidence.FirstOrDefault(e => e.Id == evidenceId);
        if (evidence is null)
            return Result.Failure<DisputeEvidenceResult>("Evidence not found");

        return Result.Success(new DisputeEvidenceResult(
            evidence.Id, evidence.UploadedBy, evidence.FileUrl, evidence.Description, evidence.CreatedAt, evidence.FileHash));
    }

    /// <summary>
    /// Escalates an active dispute to the SENIOR review tier (spec §11/§18): the dispute is
    /// stamped escalated and moved to <see cref="DisputeStatus.Escalated"/>, where rulings are
    /// final (no appeal window) and require the senior-administrator quorum. This is distinct
    /// from the old soft "send back to the queue" escalate (now <see cref="DisputeStatus.UnderReview"/>
    /// reachable only via workflow transitions) — an admin who wants another pair of eyes simply
    /// assigns the case (AssignDisputeAsync).
    /// </summary>
    public async Task<Result<DisputeResult>> EscalateDisputeAsync(EscalateDisputeCommand command)
    {
        return await WithLock(command.DisputeId, async () =>
        {
            var dispute = await _repository.GetByIdAsync(command.DisputeId);
            if (dispute is null)
                return Result.Failure<DisputeResult>("Dispute not found");

            if (dispute.Escalated)
                return Result.Failure<DisputeResult>("Dispute is already escalated to the senior review tier");

            if (dispute.Status is not (DisputeStatus.Open or DisputeStatus.UnderReview))
                return Result.Failure<DisputeResult>(
                    "Only open or under-review disputes can be escalated to the senior review tier");

            dispute.MarkEscalated(command.EscalatedBy, command.Notes);
            await _repository.UpdateAsync(dispute);

            await NotifyAsync(dispute.OpenedBy, "dispute.escalated",
                "Dispute Escalated to Senior Review",
                "Your dispute has been escalated to the senior review tier — the next ruling on it is final.");

            return Result.Success(Map(dispute));
        });
    }

    public async Task<Result<DisputeResult>> ResolveDisputeAsync(ResolveDisputeCommand command)
    {
        return await WithLock(command.DisputeId, async () =>
        {
            var dispute = await _repository.GetByIdAsync(command.DisputeId);
            if (dispute is null)
                return Result.Failure<DisputeResult>("Dispute not found");

            if (dispute.Status != DisputeStatus.Open && dispute.Status != DisputeStatus.UnderReview && dispute.Status != DisputeStatus.Escalated)
                return Result.Failure<DisputeResult>("Dispute is already resolved or dismissed");

            // Anchor the evidence set at ruling time (merkle root over evidence + message hashes)
            // so the parties can later prove what existed when the ruling was made.
            var merkleRoot = ComputeEvidenceRoot(dispute, command.Resolution);

            dispute.Resolve(command.ResolvedBy, command.Resolution, command.Severity, command.FaultParty,
                command.AdminNotes, command.ResolutionType, command.BuyerBps, command.SellerBps, merkleRoot);
            await _repository.UpdateAsync(dispute);

            await NotifyAsync(dispute.OpenedBy, "dispute.resolved",
                "Dispute Resolved",
                $"Your dispute has been resolved. Resolution: {command.Resolution}");

            return Result.Success(Map(dispute));
        });
    }

    public async Task<Result<DisputeResult>> DismissDisputeAsync(DismissDisputeCommand command)
    {
        return await WithLock(command.DisputeId, async () =>
        {
            var dispute = await _repository.GetByIdAsync(command.DisputeId);
            if (dispute is null)
                return Result.Failure<DisputeResult>("Dispute not found");

            if (dispute.Status != DisputeStatus.Open && dispute.Status != DisputeStatus.UnderReview && dispute.Status != DisputeStatus.Escalated)
                return Result.Failure<DisputeResult>("Dispute is already resolved or dismissed");

            dispute.Dismiss(command.DismissedBy, command.Reason, command.AdminNotes);
            await _repository.UpdateAsync(dispute);

            await NotifyAsync(dispute.OpenedBy, "dispute.dismissed",
                "Dispute Dismissed",
                $"Your dispute has been dismissed. Reason: {command.Reason}");

            return Result.Success(Map(dispute));
        });
    }

    public async Task<Result<DisputeMessageResult>> AddMessageAsync(AddMessageCommand command)
    {
        var dispute = await _repository.GetByIdAsync(command.DisputeId);
        if (dispute is null)
            return Result.Failure<DisputeMessageResult>("Dispute not found");

        if (dispute.Status is DisputeStatus.Resolved or DisputeStatus.Dismissed or DisputeStatus.Finalized)
            return Result.Failure<DisputeMessageResult>("Cannot add messages to a resolved or dismissed dispute");

        // Auto-moderate: detect off-platform contact and flag for review. When no
        // moderation service is wired in (legacy constructor) the message is accepted
        // unmoderated.
        var flagged = command.Flagged;
        var flaggedReason = command.FlaggedReason;
        if (_moderationService is not null)
        {
            var moderation = _moderationService.Moderate(command.Message);
            flagged = flagged || moderation.Flagged;
            flaggedReason = flaggedReason ?? moderation.Reason;
        }

        var message = new Domain.DisputeMessage(
            command.DisputeId, command.SenderId, command.Message, command.IsAdminMessage,
            command.SenderRole, flagged, flaggedReason);
        await _repository.AddMessageAsync(message);

        return Result.Success(new DisputeMessageResult(
            message.Id, message.SenderId, message.Message, message.IsAdminMessage, message.CreatedAt,
            message.SenderRole, message.Flagged, message.FlaggedReason));
    }

    /// <summary>
    /// One-time party appeal of a ruling. Reopens the case at the senior tier;
    /// the next ruling on it is final (Resolve/Dismiss land on Finalized).
    /// </summary>
    public async Task<Result<DisputeResult>> AppealDisputeAsync(Guid disputeId, Guid appealedBy, string? notes = null)
    {
        return await WithLock(disputeId, async () =>
        {
            var dispute = await _repository.GetByIdAsync(disputeId);
            if (dispute is null)
                return Result.Failure<DisputeResult>("Dispute not found");

            if (dispute.Status is not (DisputeStatus.Resolved or DisputeStatus.Dismissed))
                return Result.Failure<DisputeResult>("Only resolved or dismissed disputes can be appealed");
            if (dispute.Appealed)
                return Result.Failure<DisputeResult>("This dispute has already been appealed");

            dispute.Appeal(appealedBy, notes);
            await _repository.UpdateAsync(dispute);

            await NotifyAsync(dispute.OpenedBy, "dispute.appealed",
                "Dispute Appeal Filed",
                "Your appeal has been filed and the case has been raised to the senior review tier.");

            return Result.Success(Map(dispute));
        });
    }

    /// <summary>Assigns the admin handling a dispute (round-robin at open or self-assign).</summary>
    public async Task<Result<DisputeResult>> AssignDisputeAsync(Guid disputeId, Guid adminId)
    {
        return await WithLock(disputeId, async () =>
        {
            var dispute = await _repository.GetByIdAsync(disputeId);
            if (dispute is null)
                return Result.Failure<DisputeResult>("Dispute not found");

            if (dispute.Status is DisputeStatus.Resolved or DisputeStatus.Dismissed or DisputeStatus.Finalized)
                return Result.Failure<DisputeResult>("Cannot assign a closed dispute");

            dispute.AssignTo(adminId);
            await _repository.UpdateAsync(dispute);
            return Result.Success(Map(dispute));
        });
    }

    /// <summary>
    /// Deterministic tamper-evident root over every evidence + message + the ruling text.
    /// Each item is hashed into its own leaf and combined into a real merkle root via
    /// <see cref="Domain.MerkleTreeHelper"/> (C5), so the parties can later prove which
    /// evidence existed at ruling time.
    /// </summary>
    internal static string ComputeEvidenceRoot(Domain.Dispute dispute, string rulingText)
    {
        var leaves = new List<string>();

        foreach (var ev in dispute.Evidence.OrderBy(e => e.CreatedAt))
        {
            var contentHash = !string.IsNullOrWhiteSpace(ev.FileHash)
                ? ev.FileHash
                : Domain.MerkleTreeHelper.Hash($"evidence|{ev.Id:N}|{ev.FileUrl}");
            leaves.Add(Domain.MerkleTreeHelper.Hash($"evidence|{ev.Id:N}|{ev.UploadedBy:N}|{contentHash}"));
        }

        foreach (var m in dispute.Messages.OrderBy(m => m.CreatedAt))
        {
            leaves.Add(Domain.MerkleTreeHelper.Hash($"message|{m.Id:N}|{m.SenderId:N}|{Domain.MerkleTreeHelper.Hash(m.Message)}|{m.CreatedAt:O}"));
        }

        leaves.Add(Domain.MerkleTreeHelper.Hash($"ruling|{rulingText}"));

        return Domain.MerkleTreeHelper.ComputeRoot(leaves);
    }

    public async Task<Result<IReadOnlyList<DisputeMessageResult>>> GetMessagesAsync(Guid disputeId,
        DateTimeOffset? before = null, int? limit = null)
    {
        var dispute = await _repository.GetByIdAsync(disputeId);
        if (dispute is null)
            return Result.Failure<IReadOnlyList<DisputeMessageResult>>("Dispute not found");

        var messages = await _repository.GetMessagesAsync(disputeId, before, limit);
        return Result.Success<IReadOnlyList<DisputeMessageResult>>(
            messages.Select(m => new DisputeMessageResult(
                m.Id, m.SenderId, m.Message, m.IsAdminMessage, m.CreatedAt)).ToList());
    }

    private async Task<Result<T>> WithLock<T>(Guid disputeId, Func<Task<Result<T>>> action)
    {
        await using var handle = await _lockService.AcquireLockAsync(LockKey(disputeId), LockTimeout);
        if (handle is null)
            return Result.Failure<T>("Unable to process request right now due to high concurrency. Please try again.");

        return await action();
    }

    private async Task NotifyAsync(Guid userId, string eventType, string subject, string body)
    {
        try
        {
            await _notificationService.SendAsync(new SendNotificationCommand(
                userId, eventType, "in-app", userId.ToString(), subject, body));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send notification for event {EventType} to user {UserId}", eventType, userId);
        }
    }

    private static DisputeResult Map(Domain.Dispute d) => new(
        d.Id, d.TransactionId, d.Status.ToString(), d.Reason, d.OpenedBy, d.CreatedAt,
        d.ResolvedBy, d.ResolvedAt, d.Resolution, d.AdminNotes,
        d.Evidence.Select(e => new DisputeEvidenceResult(
            e.Id, e.UploadedBy, e.FileUrl, e.Description, e.CreatedAt, e.FileHash)).ToList(),
        d.Messages.Select(m => new DisputeMessageResult(
            m.Id, m.SenderId, m.Message, m.IsAdminMessage, m.CreatedAt,
            m.SenderRole, m.Flagged, m.FlaggedReason)).ToList(),
        d.Severity?.ToString(),
        d.FaultParty?.ToString(),
        d.EvidenceDeadline, d.SlaDeadline, d.AssignedAdminId,
        d.AppealDeadline,
        d.Escalated, d.Appealed,
        d.ResolutionType?.ToString(), d.ResolutionBuyerBps, d.ResolutionSellerBps, d.EvidenceMerkleRoot);
}
