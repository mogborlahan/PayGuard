using System.ComponentModel.DataAnnotations;

namespace PayGuard.Shared.DTOs;

public record SubmitDocumentRequest(
    [Required] string DocumentType,
    [Required, Url(ErrorMessage = "File URL must be a valid absolute URL")] string FileUrl);

public class ReviewDocumentRequest : IValidatableObject
{
    [Required(ErrorMessage = "Approval decision is required")]
    public bool Approved { get; init; }

    [StringLength(500, ErrorMessage = "Rejection reason must not exceed 500 characters")]
    public string? RejectionReason { get; init; }

    [StringLength(1000, ErrorMessage = "Notes must not exceed 1000 characters")]
    public string? Notes { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Approved && string.IsNullOrWhiteSpace(RejectionReason))
        {
            yield return new ValidationResult(
                "Rejection reason is required when rejecting a document",
                [nameof(RejectionReason)]);
        }
    }
}
