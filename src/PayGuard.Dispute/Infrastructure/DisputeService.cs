using PayGuard.Dispute.Application;
using PayGuard.Dispute.Domain;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.Enums;

namespace PayGuard.Dispute.Infrastructure;

using Dispute = PayGuard.Dispute.Domain.Dispute;

public class DisputeService : IDisputeService
{
    private readonly IDisputeRepository _repository;

    public DisputeService(IDisputeRepository repository)
    {
        _repository = repository;
    }

    public async Task<Result<DisputeResult>> OpenDisputeAsync(OpenDisputeCommand command)
    {
        var existing = await _repository.GetByTransactionAsync(command.TransactionId);
        if (existing.Any(d => d.Status == DisputeStatus.Open || d.Status == DisputeStatus.UnderReview))
            return Result.Failure<DisputeResult>("An active dispute already exists for this transaction");

        var dispute = new Dispute(command.TransactionId, command.OpenedBy, command.Reason);
        await _repository.AddAsync(dispute);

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

    public async Task<Result<IReadOnlyList<DisputeResult>>> GetDisputesByStatusAsync(DisputeStatus status)
    {
        var disputes = await _repository.GetByStatusAsync(status);
        return Result.Success<IReadOnlyList<DisputeResult>>(
            disputes.Select(Map).ToList());
    }

    public async Task<Result<DisputeEvidenceResult>> AddEvidenceAsync(AddEvidenceCommand command)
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
    }

    public async Task<Result<DisputeResult>> EscalateDisputeAsync(EscalateDisputeCommand command)
    {
        var dispute = await _repository.GetByIdAsync(command.DisputeId);
        if (dispute is null)
            return Result.Failure<DisputeResult>("Dispute not found");

        if (dispute.Status != DisputeStatus.Open)
            return Result.Failure<DisputeResult>("Only open disputes can be escalated");

        dispute.Escalate(command.EscalatedBy, command.Notes);
        await _repository.UpdateAsync(dispute);
        return Result.Success(Map(dispute));
    }

    public async Task<Result<DisputeResult>> ResolveDisputeAsync(ResolveDisputeCommand command)
    {
        var dispute = await _repository.GetByIdAsync(command.DisputeId);
        if (dispute is null)
            return Result.Failure<DisputeResult>("Dispute not found");

        if (dispute.Status != DisputeStatus.Open && dispute.Status != DisputeStatus.UnderReview)
            return Result.Failure<DisputeResult>("Dispute is already resolved or dismissed");

        dispute.Resolve(command.ResolvedBy, command.Resolution, command.AdminNotes);
        await _repository.UpdateAsync(dispute);

        return Result.Success(Map(dispute));
    }

    public async Task<Result<DisputeResult>> DismissDisputeAsync(DismissDisputeCommand command)
    {
        var dispute = await _repository.GetByIdAsync(command.DisputeId);
        if (dispute is null)
            return Result.Failure<DisputeResult>("Dispute not found");

        if (dispute.Status != DisputeStatus.Open && dispute.Status != DisputeStatus.UnderReview)
            return Result.Failure<DisputeResult>("Dispute is already resolved or dismissed");

        dispute.Dismiss(command.DismissedBy, command.Reason, command.AdminNotes);
        await _repository.UpdateAsync(dispute);

        return Result.Success(Map(dispute));
    }

    private static DisputeResult Map(Domain.Dispute d) => new(
        d.Id, d.TransactionId, d.Status.ToString(), d.Reason, d.OpenedBy, d.CreatedAt,
        d.ResolvedBy, d.ResolvedAt, d.Resolution, d.AdminNotes,
        d.Evidence.Select(e => new DisputeEvidenceResult(
            e.Id, e.UploadedBy, e.FileUrl, e.Description, e.CreatedAt)).ToList());
}
