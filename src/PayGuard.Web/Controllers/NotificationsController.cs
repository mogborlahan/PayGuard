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
    private readonly DeviceTokenRepository _deviceTokenRepository;
    private readonly NotificationDigestService _digestService;

    public NotificationsController(
        NotificationService notificationService,
        DeviceTokenRepository deviceTokenRepository,
        NotificationDigestService digestService)
    {
        _notificationService = notificationService;
        _deviceTokenRepository = deviceTokenRepository;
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

    #region Push Notification Device Tokens

    /// <summary>
    /// Register a device token for push notifications (FCM).
    /// Called by mobile/web clients on first launch and periodically to keep tokens fresh.
    /// </summary>
    [HttpPost("devices")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> RegisterDevice([FromBody] RegisterDeviceTokenRequest request)
    {
        var userId = GetUserId();

        var validPlatforms = new[] { "android", "ios", "web" };
        if (!validPlatforms.Contains(request.Platform.ToLowerInvariant()))
            return BadRequest(new ErrorResponse(
                $"Invalid platform. Allowed: {string.Join(", ", validPlatforms)}", 400));

        var token = await _deviceTokenRepository.RegisterTokenAsync(userId, request.Token, request.Platform);
        return Ok(new { id = token.Id, platform = token.Platform, isActive = token.IsActive });
    }

    /// <summary>
    /// Unregister a device token (e.g., on logout or when the user disables push).
    /// </summary>
    [HttpDelete("devices/{token}")]
    [ProducesResponseType(200)]
    public async Task<IActionResult> UnregisterDevice(string token)
    {
        await _deviceTokenRepository.UnregisterTokenAsync(token);
        return Ok(new { message = "Device token unregistered" });
    }

    /// <summary>
    /// Unregister all device tokens for the current user (e.g., on logout-all).
    /// </summary>
    [HttpDelete("devices")]
    [ProducesResponseType(200)]
    public async Task<IActionResult> UnregisterAllDevices()
    {
        var userId = GetUserId();
        await _deviceTokenRepository.UnregisterAllUserTokensAsync(userId);
        return Ok(new { message = "All device tokens unregistered" });
    }

    #endregion

}

