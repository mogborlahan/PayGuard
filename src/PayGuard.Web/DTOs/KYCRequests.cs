using System.ComponentModel.DataAnnotations;
using PayGuard.Shared.DTOs;

namespace PayGuard.Web.DTOs;

// SubmitDocumentRequest, ReviewDocumentRequest moved to PayGuard.Shared.DTOs.
// UploadKycDocumentRequest stays here — depends on IFormFile (ASP.NET Core).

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
