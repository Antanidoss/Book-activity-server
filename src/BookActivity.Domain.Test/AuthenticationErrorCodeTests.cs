using System.Text.Json;
using AutoMapper;
using BookActivity.Api.Controllers;
using BookActivity.Application.Models;
using BookActivity.Common.Test;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public class AuthenticationErrorCodeTests : BaseTest
{
    [Test]
    public async Task InvalidCredentialsAndLockedUserHaveTheSameErrorCode()
    {
        await WithServicesAsync(async (services, _) =>
        {
            var users = services.GetRequiredService<UserManager<AppUser>>();
            var user = await users.FindByIdAsync(_currentUser.Id.ToString());
            Assert.That((await users.AddPasswordAsync(user, "ValidPassword123!")).Succeeded, Is.True);
            var controller = new AppUserController(services.GetRequiredService<IMediatorHandler>(), services.GetRequiredService<IMapper>());

            async Task<string> TryLogin(string email, string password)
            {
                var result = await controller.AuthenticationAsync(new AuthenticationModel { Email = email, Password = password });
                var json = JsonSerializer.SerializeToElement(result, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                Assert.That(json.GetProperty("success").GetBoolean(), Is.False);
                Assert.That(json.TryGetProperty("errorCode", out var code) && code.GetInt32() == 1002, Is.True);
                return json.GetProperty("errorMessage").GetString();
            }

            var unknown = await TryLogin("missing@example.com", "wrong");
            for (var i = 0; i < 5; i++)
                Assert.That(await TryLogin("test@example.com", "wrong"), Is.EqualTo(unknown));
            Assert.That(await TryLogin("test@example.com", "ValidPassword123!"), Is.EqualTo(unknown));
        });
    }
}
