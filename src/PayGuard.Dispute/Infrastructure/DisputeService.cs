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
    private readonly ILogger<DisputeService> _logger;

    private static string LockKey(Guid disputeId) => $"dispute:{disputeId:N}";
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(10);

    public DisputeService(
        DisputeRepository repository,
        NotificationService notificationService,
        IDistributedLockService lockService,
        ILogger<DisputeService> logger)
    {
        _repository = repository;
        _notificationService = notificationService;
        _lockService = lockService;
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
            return Result.Failure<DisputeEvidenceResult>("Cannot add evidence to a resolved or dismissed dispute");

            dispute.AddEvidence(command.UploadedBy, command.FileUrl, command.Description);
            await _repository.UpdateAsync(dispute);

            var evidence = dispute.Evidence.Last();
            return Result.Success(new DisputeEvidenceResult(
                evidence.Id, evidence.UploadedBy, evidence.FileUrl, evidence.Description, evidence.CreatedAt));
        });
    }

    public async Task<Result<DisputeResult>> EscalateDisputeAsync(EscalateDisputeCommand command)
    {
        return await WithLock(command.DisputeId, async () =>
        {
            var dispute = await _repository.GetByIdAsync(command.DisputeId);
            if (dispute is null)
                return Result.Failure<DisputeResult>("Dispute not found");

            if (dispute.Status != DisputeStatus.Open)
                return Result.Failure<DisputeResult>("Only open disputes can be escalated");

            dispute.Escalate(command.EscalatedBy, command.Notes);
            await _repository.UpdateAsync(dispute);

            await NotifyAsync(dispute.OpenedBy, "dispute.escalated",
                "Dispute Under Review",
                "Your dispute has been escalated and is now under review by an admin.");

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

            if (dispute.Status != DisputeStatus.Open && dispute.Status != DisputeStatus.UnderReview)
                return Result.Failure<DisputeResult>("Dispute is already resolved or dismissed");

            dispute.Resolve(command.ResolvedBy, command.Resolution, command.Severity, command.FaultParty, command.AdminNotes);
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

            if (dispute.Status != DisputeStatus.Open && dispute.Status != DisputeStatus.UnderReview)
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

        if (dispute.Status is DisputeStatus.Resolved or DisputeStatus.Dismissed)
            return Result.Failure<DisputeMessageResult>("Cannot add messages to a resolved or dismissed dispute");

        var message = new Domain.DisputeMessage(
            command.DisputeId, command.SenderId, command.Message, command.IsAdminMessage);
        await _repository.AddMessageAsync(message);

        return Result.Success(new DisputeMessageResult(
            message.Id, message.SenderId, message.Message, message.IsAdminMessage, message.CreatedAt));
    }

    public async Task<Result<IReadOnlyList<DisputeMessageResult>>> GetMessagesAsync(Guid disputeId)
    {
        var dispute = await _repository.GetByIdAsync(disputeId);
        if (dispute is null)
            return Result.Failure<IReadOnlyList<DisputeMessageResult>>("Dispute not found");

        var messages = await _repository.GetMessagesAsync(disputeId);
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
            e.Id, e.UploadedBy, e.FileUrl, e.Description, e.CreatedAt)).ToList(),
        d.Messages.Select(m => new DisputeMessageResult(
            m.Id, m.SenderId, m.Message, m.IsAdminMessage, m.CreatedAt)).ToList(),
        d.Severity?.ToString(),
        d.FaultParty?.ToString());
}
