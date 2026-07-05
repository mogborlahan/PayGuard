using PayGuard.KYC.Application;
using PayGuard.KYC.Domain;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.Enums;

namespace PayGuard.KYC.Infrastructure;

public class KYCService : IKYCService
{
    private readonly IKYCRepository _repository;

    public KYCService(IKYCRepository repository)
    {
        _repository = repository;
    }

    public async Task<Result<KycDocumentResult>> SubmitDocumentAsync(SubmitDocumentCommand command)
    {
        if (!Enum.TryParse<DocumentType>(command.DocumentType, ignoreCase: true, out var docType))
            return Result.Failure<KycDocumentResult>($"Invalid document type: {command.DocumentType}");

        var document = new KYCDocument(command.UserId, docType, command.FileUrl);
        await _repository.AddAsync(document);

        return Result.Success(Map(document));
    }

    public async Task<Result<IReadOnlyList<KycDocumentResult>>> GetUserDocumentsAsync(Guid userId)
    {
        var documents = await _repository.GetByUserIdAsync(userId);
        return Result.Success<IReadOnlyList<KycDocumentResult>>(
            documents.Select(Map).ToList());
    }

    public async Task<Result<KycDocumentResult>> ReviewDocumentAsync(ReviewDocumentCommand command)
    {
        var document = await _repository.GetByIdAsync(command.DocumentId);
        if (document is null)
            return Result.Failure<KycDocumentResult>("Document not found");

        if (document.Status != KYCStatus.Pending)
            return Result.Failure<KycDocumentResult>("Document is not pending review");

        if (command.Approved)
        {
            document.Approve(command.ReviewerId, command.Notes);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(command.RejectionReason))
                return Result.Failure<KycDocumentResult>("Rejection reason is required");

            document.Reject(command.ReviewerId, command.RejectionReason, command.Notes);
        }

        await _repository.UpdateAsync(document);
        return Result.Success(Map(document));
    }

    public async Task<Result<IReadOnlyList<KycDocumentResult>>> GetPendingReviewsAsync()
    {
        var documents = await _repository.GetByStatusAsync(KYCStatus.Pending);
        return Result.Success<IReadOnlyList<KycDocumentResult>>(
            documents.Select(Map).ToList());
    }

    private static KycDocumentResult Map(KYCDocument d) => new(
        d.Id, d.UserId, d.DocumentType.ToString(), d.FileUrl, d.Status.ToString(),
        d.CreatedAt, d.ReviewedBy, d.ReviewedAt, d.RejectionReason, d.Notes);
}
