using System.ComponentModel.DataAnnotations;

namespace PayGuard.Web.DTOs;

/// <summary>
/// Error report submitted by the mobile app (or any client) to the public
/// <c>POST /api/v1/errors/report</c> endpoint. Messages are normalized to a
/// single line and truncated on the server before being stored.
/// </summary>
public record MobileErrorReportRequest(
    [Required, StringLength(2000)] string Message,
    [StringLength(200)] string? ExceptionType = null,
    [StringLength(8000)] string? StackTrace = null,
    [StringLength(64)] string? CorrelationId = null,
    Guid? UserId = null,
    [StringLength(2000)] string? Metadata = null);