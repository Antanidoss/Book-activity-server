using BookActivity.Application.Interfaces.Services;
using System.Security.Claims;

namespace BookActivity.Api.Middleware;

public sealed class CurrentUserMiddleware(RequestDelegate next)
{
    public async Task Invoke(HttpContext context, IAppUserService users)
    {
        if (context.User.Identity?.IsAuthenticated == true &&
            Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            context.Items["User"] = await users.GetCurrentUserByIdAsync(userId);
        await next(context);
    }
}
