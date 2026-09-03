using System.Collections.Concurrent;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using PayGuard.Admin.Infrastructure.Logging;
using PayGuard.Shared.DTOs;
using PayGuard.Web.DTOs;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Public endpoint for clients (currently the mobile app) to report runtime errors.
/// Reported errors are enqueued into the shared error-events pipeline as
/// <see cref="ErrorSource.Mobile"/> entries, so they appear in the admin
/// "Error Events" section like every other system error.
/// <para>
/// Anonymous by design — crashes happen before login too. Rate-limited to prevent
/// flooding; the message is normalized to a one-liner and truncated server-side.
/// </para>
/// </summary>
[ApiController]
// Client-facing path is /api/v1/errors/report (the version convention inserts the v1/).
[Route("api/errors")]
[AllowAnonymous]
[EnableRateLimiting("ErrorReport")]
public class ErrorReportsController : ControllerBase
{
    private readonly ConcurrentQueue<ErrorLogEntry> _errorQueue;

    public ErrorReportsController(ConcurrentQueue<ErrorLogEntry> errorQueue)
    {
        _errorQueue = errorQueue;
    }

    /// <summary>
    /// Records a client-side error (unhandled JS exception, network failure, ...).
    /// Returns 202 Accepted — the event is queued and persisted asynchronously.
    /// </summary>
    [HttpPost("report")]
    [ProducesResponseType(202)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public IActionResult Report([FromBody] MobileErrorReportRequest request)
    {
        var message = ImmuDbErrorEventStore.NormalizeMessage(request.Message);
        if (string.IsNullOrWhiteSpace(message))
            return BadRequest(new ErrorResponse("Message is required", 400));

        // The mobile app has no .NET exception types; classify from the type/message hints.
        var category = ErrorCategoryMapper.FromCategoryName(request.ExceptionType ?? request.Message)
                        ?? ErrorCategory.Unknown;

        var entry = new ErrorLogEntry(
            ErrorSource.Mobile,
            ErrorSeverity.Error,
            category,
            message,
            Truncate(request.ExceptionType, 200),
            Truncate(request.StackTrace, 2000),
            Truncate(request.CorrelationId, 64),
            "PayGuard.Mobile")
        {
            UserId = request.UserId,
            Metadata = request.Metadata
        };

        _errorQueue.Enqueue(entry);
        return Accepted();
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value)) return value;
        return value.Length <= maxLength ? value : value[..maxLength];
    }
}