using Microsoft.AspNetCore.SignalR;
using NeuroLearn.Infrastructure;

// No client-callable methods or client-selected groups. The JWT handler validates sub and session.
public sealed class InboxHub : Hub;

public sealed class InboxUserId : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection) => connection.User?.Identity?.Name;
}

public sealed class InboxSignal(IHubContext<InboxHub> hub, ILogger<InboxSignal> log) : IInboxSignal
{
    public async Task Changed(Guid owner, bool signInRequired)
    {
        // Send only an invalidation. Reading the actual content always requires a current session.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            await hub.Clients.User(owner.ToString()).SendAsync("InboxChanged", signInRequired, timeout.Token);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Inbox signal failed after commit; clients will reconcile on their next poll.");
        }
    }
}
