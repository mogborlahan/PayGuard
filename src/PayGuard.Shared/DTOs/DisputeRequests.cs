using System.ComponentModel.DataAnnotations;
using PayGuard.Shared.Enums;

namespace PayGuard.Shared.DTOs;

public record OpenDisputeRequest(
    [Required, StringLength(2000)] string Reason);

public record AddEvidenceRequest(
    [Required, Url(ErrorMessage = "File URL must be a valid absolute URL")] string FileUrl,
    [StringLength(1000)] string? Description);

public record ResolveDisputeRequest(
    [Required, StringLength(500)] string Resolution,
    [Required] DisputeSeverity Severity,
    [Required] FaultParty FaultParty,
    [StringLength(2000)] string? AdminNotes = null);

public record DismissDisputeRequest(
    [Required, StringLength(1000)] string Reason,
    [StringLength(2000)] string? AdminNotes);

public record AddDisputeMessageRequest(
    [Required, StringLength(5000, ErrorMessage = "Message must not exceed 5000 characters")] string Message);
