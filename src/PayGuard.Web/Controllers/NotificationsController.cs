using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.DTOs;
using PayGuard.Web.DTOs;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Manages user notifications: listing notifications, tracking unread counts,
/// marking notifications as read, and managing notification preferences.
/// Also handles push notification device token registration for FCM.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
[EnableRateLimiting("Global")]
public class NotificationsController : BaseController
{
    private readonly NotificationService _notificationService;
    private readonly NotificationDigestService _digestService;

    public NotificationsController(
        NotificationService notificationService,
        NotificationDigestService digestService)
    {
        _notificationService = notificationService;
        _digestService = digestService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<NotificationResult>), 200)]
    public async Task<IActionResult> List([FromQuery] bool unreadOnly = false, [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
    {
        var userId = GetUserId();
        var result = await _notificationService.GetUserNotificationsAsync(userId, unreadOnly, page, pageSize);
        return Ok(result.Value ?? []);
    }

    [HttpGet("unread-count")]
    [ProducesResponseType(200)]
    public async Task<IActionResult> GetUnreadCount()
    {
        var userId = GetUserId();
        var result = await _notificationService.GetUnreadCountAsync(userId);
        return Ok(new { count = result.Value });
    }

    [HttpPost("{id:guid}/read")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> MarkAsRead(Guid id)
    {
        var userId = GetUserId();
        var result = await _notificationService.MarkAsReadAsync(id, userId);

        if (result.IsFailure)
            return NotFound(new ErrorResponse(result.Error!, 404));

        return Ok(new { message = "Notification marked as read" });
    }

    /// <summary>
    /// Get all notification preferences for the current user.
    /// Defaults are created automatically if none exist.
    /// </summary>
    [HttpGet("preferences")]
    [ProducesResponseType(typeof(IReadOnlyList<NotificationPreferenceResult>), 200)]
    public async Task<IActionResult> GetPreferences()
    {
        var userId = GetUserId();
        var result = await _notificationService.GetPreferencesAsync(userId);
        return Ok(result.Value ?? []);
    }

    /// <summary>
    /// Update a notification preference for the current user.
    /// Allows enabling/disabling specific channels for specific event types.
    /// </summary>
    [HttpPut("preferences")]
    [ProducesResponseType(typeof(NotificationPreferenceResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SetPreference([FromBody] SetNotificationPreferenceRequest request)
    {
        var userId = GetUserId();
        var result = await _notificationService.SetPreferenceAsync(new SetPreferenceCommand(
            userId, request.EventType, request.Channel, request.IsEnabled));

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    #region Notification Digest

    /// <summary>
    /// Get a categorized digest of all unread notifications for the current user.
    /// Returns notifications grouped by category (e.g., Disputes, Transactions, Security).
    /// </summary>
    [HttpGet("digest")]
    [ProducesResponseType(typeof(NotificationDigestResult), 200)]
    public async Task<IActionResult> GetDigest()
    {
        var userId = GetUserId();
        var digest = await _digestService.GetDigestAsync(userId);
        return Ok(digest);
    }

    #endregion

    // Device token management has been removed from the user-facing API.
    // Device registration is handled server-side or via admin endpoints only.

}

