using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using SchoolElections.Common;

namespace SchoolElections.Hubs;

// Students connect and join a group named "class-{classId}" so we can push
// a warning/closing message to everyone currently voting in that class.
// The admin connects and joins "admins" to get the "time's up" alert.
[Authorize]
public class VotingHub : Hub
{
    public async Task JoinClassGroup(long classId)
    {
        var user = Context.User;
        var role = user?.GetRole() ?? string.Empty;

        var allowed = role switch
        {
            "SuperAdmin" => true,
            "Admin" => user!.GetAdminClassId() == classId,
            "Student" => user!.GetClassId() == classId,
            _ => false
        };

        if (!allowed)
            throw new HubException("You are not authorized to join this class group.");

        await Groups.AddToGroupAsync(Context.ConnectionId, $"class-{classId}");
    }

    [Authorize(Roles = "Admin,SuperAdmin")]
    public async Task JoinAdminGroup()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, "admins");
    }
}
