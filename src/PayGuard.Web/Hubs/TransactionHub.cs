using Microsoft.AspNetCore.SignalR;

namespace PayGuard.Web.Hubs;

public class TransactionHub : Hub
{
    public async Task JoinTransactionGroup(string transactionId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"transaction:{transactionId}");
    }

    public async Task LeaveTransactionGroup(string transactionId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"transaction:{transactionId}");
    }

    public async Task JoinUserGroup(string userId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"user:{userId}");
    }
}
