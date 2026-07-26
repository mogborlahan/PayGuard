using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace PayGuard.Web.Hubs;

/// <summary>
/// SignalR hub for real-time notification delivery.
/// Clients join their user group to receive notification updates
/// (e.g., new dispute opened, transaction status changed, KYC approved).
///
/// Connected to by:
///   - Web frontends (live notification badge updates)
///   - React Native mobile client (push notification fallback)
///
/// Server-side sends via:
///   <c>IHubContext&lt;NotificationHub&gt;.Clients.Group("user:{userId}").SendAsync("NotificationReceived", ...)</c>
/// </summary>
[Authorize]
public class NotificationHub : Hub
{
    /// <summary>
    /// Joins the caller to their personal notification group.
    /// Call this on every connection (including after reconnect).
    /// The userId should be the authenticated user's GUID string.
    /// </summary>
    public async Task JoinUserGroup(string userId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"user:{userId}");
    }

    /// <summary>
    /// Leaves the caller's personal notification group.
    /// </summary>
    public async Task LeaveUserGroup(string userId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"user:{userId}");
    }
}
