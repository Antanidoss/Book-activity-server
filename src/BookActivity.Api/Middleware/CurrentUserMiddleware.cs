using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Queries.AppUserQueries.GetCurrentUser;
using BookActivity.Domain.Validations;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Authentication;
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
            var membership = context.Features.Get<RoleMembership>();
            var user = await mediator.SendQueryAsync(new GetCurrentUserQuery(userId,
                membership?.UserId == userId ? membership.Roles : null));
            var session = context.Features.Get<IAuthenticateResultFeature>()?.AuthenticateResult;
            user.RegistrationSession = session?.Properties?.Items.ContainsKey(CurrentUser.RegistrationSessionKey) == true;
            context.Items["User"] = user;
        }

        await next(context);
    }
}
