using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace PayGuard.Web.Hubs;

/// <summary>
/// SignalR hub for real-time admin alerts.
/// Admin users connect to receive push notifications about:
///   - New disputes opened
///   - Pending KYC reviews
///   - Fraud-flagged transactions
///   - System health warnings
///
/// Server-side sends via:
///   <c>IHubContext&lt;AdminHub&gt;.Clients.Group("admin").SendAsync("AlertReceived", ...)</c>
/// </summary>
[Authorize(Policy = "AdminOnly")]
public class AdminHub : Hub
{
    /// <summary>
    /// Joins the caller to the shared admin alert group.
    /// All connected admins receive broadcast alerts.
    /// </summary>
    public async Task JoinAdminGroup()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, "admin");
    }

    /// <summary>
    /// Leaves the admin alert group.
    /// </summary>
    public async Task LeaveAdminGroup()
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, "admin");
    }
}
