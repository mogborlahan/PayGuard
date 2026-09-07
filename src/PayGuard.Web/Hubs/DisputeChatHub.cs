using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;
using PayGuard.Dispute.Application;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Enums;

namespace PayGuard.Web.Hubs;

/// <summary>
/// Real-time SignalR hub for dispute resolution messaging (§8).
/// 
/// Clients connect with JWT auth. They join dispute groups to receive messages
/// in real time. Sending a message persists it via DisputeService (which runs
/// ModerationService) and broadcasts the persisted result to all group members.
///
/// Authorization: only the dispute buyer, seller, or an admin may join/send.
/// </summary>
public sealed class DisputeChatHub : Hub
{
    private readonly DisputeRepository _disputeRepository;
    private readonly DisputeService _disputeService;
    private readonly EscrowDbContext _escrowContext;
    private readonly SlidingWindowRateLimiter? _rateLimiter;
    private readonly ILogger<DisputeChatHub> _logger;

    private const int ChatMessageLimit = 20;
    private static readonly TimeSpan ChatMessageWindow = TimeSpan.FromMinutes(1);

    /// <summary>Disputes each connection has joined, for typing-cleanup on disconnect.</summary>
    private static readonly ConcurrentDictionary<string, (Guid UserId, HashSet<Guid> Disputes)> ConnectionDisputes = new();

    public DisputeChatHub(
        DisputeRepository disputeRepository,
        DisputeService disputeService,
        EscrowDbContext escrowContext,
        ILogger<DisputeChatHub> logger,
        SlidingWindowRateLimiter? rateLimiter = null)
    {
        _disputeRepository = disputeRepository;
        _disputeService = disputeService;
        _escrowContext = escrowContext;
        _rateLimiter = rateLimiter;
        _logger = logger;
    }

    /// <summary>Clears typing state for every dispute the connection had joined.</summary>
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var connectionId = Context.ConnectionId ?? string.Empty;
        if (ConnectionDisputes.TryRemove(connectionId, out var entry))
        {
            foreach (var disputeId in entry.Disputes)
            {
                await Clients.Group($"dispute:{disputeId}").SendAsync(
                    "userTyping",
                    new { DisputeId = disputeId.ToString(), SenderId = entry.UserId, IsTyping = false });
            }
        }
        await base.OnDisconnectedAsync(exception);
    }

    public async Task JoinDisputeGroup(string disputeId)
    {
        if (!Guid.TryParse(disputeId, out var id))
        {
            await Clients.Caller.SendAsync("Error", "Invalid dispute ID.");
            return;
        }

        var (userId, isAdmin) = GetCallerIdentity();
        if (userId is null)
        {
            await Clients.Caller.SendAsync("Error", "Not authenticated.");
            return;
        }

        if (!await IsAuthorizedAsync(id, userId.Value, isAdmin))
        {
            _logger.LogWarning("User {UserId} attempted to join dispute {DisputeId} without authorization.", userId, id);
            await Clients.Caller.SendAsync("Error", "Not authorized for this dispute.");
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, $"dispute:{id}");
        await Clients.Caller.SendAsync("JoinedDispute", disputeId);
        ConnectionDisputes.GetOrAdd(Context.ConnectionId ?? string.Empty, _ => (userId.Value, new HashSet<Guid>()))
            .Disputes.Add(id);

        // R2: announce admin presence so parties know PayGuard is watching the thread.
        if (isAdmin)
        {
            await Clients.Group($"dispute:{id}").SendAsync(
                "adminJoined", new { DisputeId = disputeId, AdminId = userId });
        }

        _logger.LogDebug("User {UserId} joined dispute {DisputeId}.", userId, id);
    }

    public async Task LeaveDisputeGroup(string disputeId)
    {
        if (!Guid.TryParse(disputeId, out var id))
            return;

        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"dispute:{id}");
        if (ConnectionDisputes.TryGetValue(Context.ConnectionId ?? string.Empty, out var entry))
            entry.Disputes.Remove(id);
    }

    /// <summary>R1: live typing indicator. Broadcasts to the whole dispute group.</summary>
    public async Task Typing(string disputeId, bool isTyping)
    {
        if (!Guid.TryParse(disputeId, out var id))
        {
            await Clients.Caller.SendAsync("Error", "Invalid dispute ID.");
            return;
        }

        var (userId, isAdmin) = GetCallerIdentity();
        if (userId is null)
        {
            await Clients.Caller.SendAsync("Error", "Not authenticated.");
            return;
        }

        if (!await IsAuthorizedAsync(id, userId.Value, isAdmin))
        {
            await Clients.Caller.SendAsync("Error", "Not authorized for this dispute.");
            return;
        }

        await Clients.Group($"dispute:{id}").SendAsync(
            "userTyping", new { DisputeId = disputeId, SenderId = userId, IsTyping = isTyping });
    }

    /// <summary>R4: admin-only chat lock (e.g. after the final ruling).</summary>
    public async Task LockChat(string disputeId)
    {
        if (!Guid.TryParse(disputeId, out var id))
            return;

        var (userId, isAdmin) = GetCallerIdentity();
        if (userId is null || !isAdmin)
        {
            await Clients.Caller.SendAsync("Error", "Only admins can lock a dispute chat.");
            return;
        }

        await Clients.Group($"dispute:{id}").SendAsync("chat:locked", new { DisputeId = disputeId });
    }

    public async Task SendMessage(string disputeId, string message)
    {
        if (!Guid.TryParse(disputeId, out var id))
        {
            await Clients.Caller.SendAsync("Error", "Invalid dispute ID.");
            return;
        }

        var (userId, isAdmin) = GetCallerIdentity();
        if (userId is null)
        {
            await Clients.Caller.SendAsync("Error", "Not authenticated.");
            return;
        }

        if (!await IsAuthorizedAsync(id, userId.Value, isAdmin))
        {
            await Clients.Caller.SendAsync("Error", "Not authorized for this dispute.");
            return;
        }

        var dispute = await _disputeRepository.GetByIdAsync(id);
        if (dispute is null)
        {
            await Clients.Caller.SendAsync("Error", "Dispute not found.");
            return;
        }

        // R4: resolved/dismissed/finalised disputes are read-only — reject the send and tell
        // the group the chat is locked.
        if (dispute.Status is DisputeStatus.Resolved or DisputeStatus.Dismissed or DisputeStatus.Finalized)
        {
            await Clients.Group($"dispute:{id}").SendAsync("chat:locked", new { DisputeId = disputeId });
            await Clients.Caller.SendAsync("Error", "Chat is locked for this dispute — it has been resolved.");
            return;
        }

        if (string.IsNullOrWhiteSpace(message))
        {
            await Clients.Caller.SendAsync("Error", "Message cannot be empty.");
            return;
        }

        // R5: same ChatMessage budget (20/min) the REST endpoint enforces.
        if (_rateLimiter is not null
            && !await _rateLimiter.IsAllowedAsync(
                $"chat:{id:N}:{userId.Value:N}", ChatMessageLimit, ChatMessageWindow))
        {
            await Clients.Caller.SendAsync("Error", "You are sending messages too quickly — please slow down.");
            return;
        }

        var command = new AddMessageCommand(
            id, userId.Value, message.Trim(),
            IsAdminMessage: isAdmin,
            SenderRole: isAdmin ? "ADMIN" : "USER");

        var result = await _disputeService.AddMessageAsync(command);

        if (result.IsFailure)
        {
            await Clients.Caller.SendAsync("Error", result.Error);
            return;
        }

        var msg = result.Value!;
        await Clients.Group($"dispute:{id}").SendAsync("NewMessage", new
        {
            msg.Id,
            msg.SenderId,
            msg.Message,
            msg.IsAdminMessage,
            msg.CreatedAt,
            msg.SenderRole,
            msg.Flagged,
            msg.FlaggedReason
        });

        // R3: moderation-flagged messages get a dedicated event so clients can surface them.
        if (msg.Flagged)
        {
            await Clients.Group($"dispute:{id}").SendAsync(
                "messageFlagged",
                new { MessageId = msg.Id, SenderId = msg.SenderId, FlaggedReason = msg.FlaggedReason });
        }

        _logger.LogDebug("Message sent to dispute {DisputeId} by {UserId} (flagged={Flagged}).", id, userId, msg.Flagged);
    }

    public async Task NotifyDisputeStatusChange(string disputeId, string status)
    {
        if (!Guid.TryParse(disputeId, out var id))
            return;

        await Clients.Group($"dispute:{id}").SendAsync("DisputeStatusChanged", new { DisputeId = disputeId, Status = status });

        // R4: terminal statuses lock the chat for the parties.
        if (status is "Resolved" or "Dismissed" or "Finalized")
        {
            await Clients.Group($"dispute:{id}").SendAsync("chat:locked", new { DisputeId = disputeId });
        }
    }

    private async Task<bool> IsAuthorizedAsync(Guid disputeId, Guid userId, bool isAdmin)
    {
        var dispute = await _disputeRepository.GetByIdAsync(disputeId);
        if (dispute is null) return false;
        if (isAdmin) return true;
        if (dispute.OpenedBy == userId) return true;

        var transaction = await _escrowContext.Transactions.FindAsync(dispute.TransactionId);
        return transaction is not null && (transaction.BuyerId == userId || transaction.SellerId == userId);
    }

    /// <summary>Role names that count as PayGuard staff for hub purposes (admin presence, chat lock).
    /// Mirrors AdminApi's login gate + permission policies — notably "SuperAdmin" (the
    /// SeniorAdminOnly role) previously fell through and was treated as a party.</summary>
    private static readonly HashSet<string> AdminRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "SuperAdmin", "Admin", "SeniorAdmin", "SupportAgent", "FraudAnalyst", "Auditor", "Viewer"
    };

    private (Guid? UserId, bool IsAdmin) GetCallerIdentity()
    {
        var subClaim = Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(subClaim, out var userId))
            return (null, false);

        var isAdmin = Context.User?.FindAll(ClaimTypes.Role)
            .Select(c => c.Value)
            .Any(r => AdminRoles.Contains(r)) == true;
        return (userId, isAdmin);
    }
}
