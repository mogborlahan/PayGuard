using System.ComponentModel.DataAnnotations;

namespace PayGuard.Web.DTOs;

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

/// <summary>
/// Request DTO for uploading a KYC document via multipart form data.
/// The file is uploaded to MinIO before the document record is created.
/// </summary>
public class UploadKycDocumentRequest : IValidatableObject
{
    private static readonly string[] AllowedContentTypes = ["image/jpeg", "image/png", "image/webp", "application/pdf"];

    [Required]
    public string DocumentType { get; init; } = null!;

    [Required(ErrorMessage = "File is required")]
    public IFormFile File { get; init; } = null!;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (File is not null)
        {
            if (File.Length < 1 || File.Length > 10 * 1024 * 1024)
            {
                yield return new ValidationResult(
                    "File size must be between 1 byte and 10 MB",
                    [nameof(File)]);
            }

            if (!AllowedContentTypes.Contains(File.ContentType))
            {
                yield return new ValidationResult(
                    $"Invalid file type. Allowed: {string.Join(", ", AllowedContentTypes)}",
                    [nameof(File)]);
            }
        }
    }
}
