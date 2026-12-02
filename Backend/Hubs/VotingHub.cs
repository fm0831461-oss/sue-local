using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.Authorization;

namespace SchoolElections.Hubs;

// Students connect and join a group named "class-{classId}" so we can push
// a warning/closing message to everyone currently voting in that class.
// The admin connects and joins "admins" to get the "time's up" alert.
[Authorize]
public class VotingHub : Hub
{
    public async Task JoinClassGroup(long classId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"class-{classId}");
    }

    public async Task JoinAdminGroup()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, "admins");
    }
}
