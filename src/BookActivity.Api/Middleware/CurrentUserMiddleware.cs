using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Queries.AppUserQueries.GetCurrentUser;
using BookActivity.Domain.Validations;
using System.Security.Claims;

namespace BookActivity.Api.Middleware;

public sealed class CurrentUserMiddleware(RequestDelegate next)
{
    public async Task Invoke(HttpContext context, IMediatorHandler mediator)
    {
        if (context.User.Identity?.IsAuthenticated == true &&
            Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            CommonValidator.ThrowExceptionIfEmpty(userId, nameof(userId));
            context.Items["User"] = await mediator.SendQueryAsync(new GetCurrentUserQuery(userId));
        }

        await next(context);
    }
}
