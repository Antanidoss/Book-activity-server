using BookActivity.Common.Test;
using BookActivity.Domain.Cache;
using BookActivity.Domain.Queries.AppUserQueries.GetCurrentUser;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public class GetCurrentUserTest : BaseTest
{
    [Test]
    public async Task GetCurrentUser_LoadsUserAndRoles()
    {
        await BeginTransactionAsync(async (services, context) =>
        {
            services.GetRequiredService<UserCache>().RemoveCurrentUser(_currentUser.Id);
            var handler = services.GetRequiredService<IRequestHandler<GetCurrentUserQuery, CurrentUser>>();

            var user = await handler.Handle(new GetCurrentUserQuery(_currentUser.Id), CancellationToken.None);

            Assert.That(user.Id, Is.EqualTo(_currentUser.Id));
            Assert.That(user.Roles, Is.Not.Null);
        });
    }
}
