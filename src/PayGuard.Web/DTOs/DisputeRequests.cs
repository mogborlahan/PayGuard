using System.ComponentModel.DataAnnotations;

namespace PayGuard.Web.DTOs;

public record OpenDisputeRequest(
    [Required, StringLength(2000)] string Reason);

public record AddEvidenceRequest(
    [Required, Url(ErrorMessage = "File URL must be a valid absolute URL")] string FileUrl,
    [StringLength(1000)] string? Description);

public record ResolveDisputeRequest(
    [Required, StringLength(500)] string Resolution,
    [StringLength(2000)] string? AdminNotes);

public record DismissDisputeRequest(
    [Required, StringLength(1000)] string Reason,
    [StringLength(2000)] string? AdminNotes);

/// <summary>
/// Request DTO for adding a message to a dispute thread.
/// </summary>
public record AddDisputeMessageRequest(
    [Required, StringLength(5000, ErrorMessage = "Message must not exceed 5000 characters")] string Message);

/// <summary>
/// Request DTO for uploading dispute evidence via multipart form data.
/// The file is uploaded to MinIO before the evidence record is created.
/// </summary>
public class UploadDisputeEvidenceRequest : IValidatableObject
{
    private static readonly string[] AllowedContentTypes = ["image/jpeg", "image/png", "image/webp", "application/pdf", "text/plain"];

    [StringLength(1000, ErrorMessage = "Description must not exceed 1000 characters")]
    public string? Description { get; init; }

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
