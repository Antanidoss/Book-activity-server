using BookActivity.Shared.Constants;
using Hangfire.Dashboard;

namespace BookActivity.Api;

internal sealed class AdminDashboardAuthorization : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context)
    {
        var http = context.GetHttpContext();
        var user = http.User;
        if (user.Identity?.IsAuthenticated != true || !user.IsInRole(RoleNamesConstants.Admin))
        {
            return false;
        }

        http.Items[DashboardImportTrigger.Parameter] = true;
        return true;
    }
}
