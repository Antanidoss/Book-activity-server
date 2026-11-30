using BookActivity.Common.Test;

using BookActivity.Domain.Models;
using BookActivity.Domain.Queries.AppUserQueries.GetCurrentUser;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Identity;

namespace BookActivity.Domain.Test;

public class GetCurrentUserTest : BaseTest
{
    [Test]
    public async Task GetCurrentUser_LoadsUserAndRoles()
    {
        await WithServicesAsync(async (services, context) =>
        {

            var roleManager = services.GetRequiredService<RoleManager<AppRole>>();
            var userManager = services.GetRequiredService<UserManager<AppUser>>();
            Assert.That((await roleManager.CreateAsync(new AppRole { Name = "Reader" })).Succeeded, Is.True);
            var storedUser = await userManager.FindByIdAsync(_currentUser.Id.ToString());
            Assert.That((await userManager.AddToRoleAsync(storedUser, "Reader")).Succeeded, Is.True);
            var handler = services.GetRequiredService<IRequestHandler<GetCurrentUserQuery, CurrentUser>>();

            var user = await handler.Handle(new GetCurrentUserQuery(_currentUser.Id), CancellationToken.None);

            Assert.That(user.Id, Is.EqualTo(_currentUser.Id));
            Assert.That(user.Roles, Does.Contain("Reader"));
            await userManager.RemoveFromRoleAsync(storedUser, "Reader");
            var refreshed = await handler.Handle(new GetCurrentUserQuery(_currentUser.Id), CancellationToken.None);
            Assert.That(refreshed.Roles, Does.Not.Contain("Reader"));
        });
    }
}
