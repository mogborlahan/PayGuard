using Microsoft.Extensions.Options;
using PayGuard.KYC.Application;
using PayGuard.KYC.Domain;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.Enums;

namespace PayGuard.KYC.Infrastructure;

public class KYCService
{
    private readonly KYCRepository _repository;
    private readonly TimeSpan _documentExpiryPeriod;

    public KYCService(KYCRepository repository, IOptions<KycExpiryOptions>? expiryOptions = null)
    {
        _repository = repository;
        _documentExpiryPeriod = expiryOptions?.Value.DocumentExpiryPeriod ?? TimeSpan.FromDays(365);
    }

    public async Task<Result<KycDocumentResult>> SubmitDocumentAsync(SubmitDocumentCommand command)
    {
        if (!Enum.TryParse<DocumentType>(command.DocumentType, ignoreCase: true, out var docType))
            return Result.Failure<KycDocumentResult>($"Invalid document type: {command.DocumentType}");

        var document = new KYCDocument(command.UserId, docType, command.FileUrl);
        await _repository.AddAsync(document);

        return Result.Success(Map(document));
    }

    /// <summary>
    /// Resubmit a previously rejected document. Creates a new KYCDocument that links back
    /// to the rejected original via PreviousVersionId for audit trail purposes.
    /// The old document's status (Rejected) and review history are preserved unchanged.
    /// </summary>
    public async Task<Result<KycDocumentResult>> ResubmitDocumentAsync(ResubmitDocumentCommand command)
    {
        // Verify the previous document exists and belongs to this user
        var previousDoc = await _repository.GetByIdAsync(command.PreviousDocumentId);
        if (previousDoc is null)
            return Result.Failure<KycDocumentResult>("Original document not found");

        if (previousDoc.UserId != command.UserId)
            return Result.Failure<KycDocumentResult>("Document does not belong to this user");

        if (previousDoc.Status != KYCStatus.Rejected && previousDoc.Status != KYCStatus.Expired)
            return Result.Failure<KycDocumentResult>("Only rejected or expired documents can be resubmitted");

        if (!Enum.TryParse<DocumentType>(command.DocumentType, ignoreCase: true, out var docType))
            return Result.Failure<KycDocumentResult>($"Invalid document type: {command.DocumentType}");

        // Create a new document version linked to the previous one
        var newDocument = new KYCDocument(command.UserId, docType, command.FileUrl, command.PreviousDocumentId);
        await _repository.AddAsync(newDocument);

        return Result.Success(Map(newDocument));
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
            // Set the document expiry date (e.g., 1 year from now)
            document.SetExpiryDate(DateTime.UtcNow.Add(_documentExpiryPeriod));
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
        // Only return BusinessRegistration documents for KYB review —
        // individual identity docs (NIN, BVN, face match, etc.) are auto-verified
        // through the Prembly integration during registration and do not require
        // manual admin review.
        var documents = await _repository.GetByStatusAsync(KYCStatus.Pending);
        var filtered = documents
            .Where(d => d.DocumentType == DocumentType.BusinessRegistration)
            .Select(Map)
            .ToList();
        return Result.Success<IReadOnlyList<KycDocumentResult>>(filtered);
    }

    /// <summary>
    /// Returns all verified documents that have passed their expiry date.
    /// Used by the KycDocumentExpiryService background job.
    /// </summary>
    public async Task<IReadOnlyList<KYCDocument>> GetExpiredDocumentsAsync()
    {
        return await _repository.GetExpiredDocumentsAsync();
    }

    /// <summary>
    /// Marks a document as expired and persists the change.
    /// </summary>
    public async Task MarkDocumentExpiredAsync(KYCDocument document)
    {
        document.MarkExpired();
        await _repository.UpdateAsync(document);
    }

    /// <summary>
    /// Resets a user's KYC by marking all their documents as Expired.
    /// This allows the user to resubmit fresh documents from scratch.
    /// Does NOT modify the user's ApplicationUser record (KYCStatus/EscrowId)
    /// — that is handled by the caller (AdminController).
    /// </summary>
    public async Task<Result> ResetUserKycAsync(Guid userId)
    {
        var documents = await _repository.GetByUserIdAsync(userId);
        if (documents.Count == 0)
            return Result.Success();

        foreach (var doc in documents)
        {
            if (doc.Status != KYCStatus.Expired)
            {
                doc.MarkExpired();
                await _repository.UpdateAsync(doc);
            }
        }

        return Result.Success();
    }

    private static KycDocumentResult Map(KYCDocument d) => new(
        d.Id, d.UserId, d.DocumentType.ToString(), d.FileUrl, d.Status.ToString(),
        d.CreatedAt, d.ReviewedBy, d.ReviewedAt, d.RejectionReason, d.Notes,
        d.ExpiresAt, d.ExpiredAt, d.PreviousVersionId);
}
