using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using SchoolElections.Common;

namespace SchoolElections.Filters;

// A teacher may only access/manage the class assigned to them in ReviewerSupervisorClassAssignment.
[AttributeUsage(AttributeTargets.Method)]
public class RequireOwnClassAttribute : ActionFilterAttribute
{
    public override void OnActionExecuting(ActionExecutingContext context)
    {
        var user = context.HttpContext.User;
        if (!user.IsAdmin()) return;

        if (!context.RouteData.Values.TryGetValue("classId", out var raw) ||
            !long.TryParse(raw?.ToString(), out var classId))
            return;

        var mine = user.GetAdminClassId();
        if (mine == null)
        {
            context.Result = new ObjectResult("You are not assigned to a class. Please contact the election admin.") { StatusCode = 403 };
            return;
        }

        if (mine.Value != classId)
        {
            context.Result = new ObjectResult("You can only manage your own class.")
            {
                StatusCode = 403
            };
        }
    }
}
