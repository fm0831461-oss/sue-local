using System.Security.Claims;

namespace SchoolElections.Common;

public static class ClaimsPrincipalExtensions
{
    public static long GetUserId(this ClaimsPrincipal user)
        => long.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public static string GetRole(this ClaimsPrincipal user)
        => user.FindFirstValue(ClaimTypes.Role) ?? string.Empty;

    public static long? GetClassId(this ClaimsPrincipal user)
    {
        var value = user.FindFirstValue("ClassId");
        return string.IsNullOrEmpty(value) ? null : long.Parse(value);
    }

    // The class assigned to the teacher from ReviewerSupervisorClassAssignment.
    public static long? GetAdminClassId(this ClaimsPrincipal user)
    {
        var value = user.FindFirstValue("AdminClassId");
        return string.IsNullOrEmpty(value) ? null : long.Parse(value);
    }

    public static bool IsAdmin(this ClaimsPrincipal user) => user.GetRole() == "Admin";
}
