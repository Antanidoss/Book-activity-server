using System.Net.Http.Json;
using BookActivity.Domain.Models;
using BookActivity.Shared.Constants;
using BookActivity.Api;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    [Test]
    public async Task ExternalLoginDoesNotIssueReaderSessionForAnAdministrator()
    {
        const string clientOrigin = "https://frontend.example";
        var backchannel = new ProviderBackchannel("Google", clientOrigin + "/api");
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
            var user = await users.FindByIdAsync(_currentUser.Id.ToString());
            await roles.CreateAsync(new AppRole { Name = RoleNamesConstants.Admin });
            await users.AddToRoleAsync(user, RoleNamesConstants.Admin);
            await users.AddLoginAsync(user, new UserLoginInfo("Google", backchannel.Key, "Google"));
            client.DefaultRequestHeaders.Remove("Origin");
            client.DefaultRequestHeaders.Add("Origin", clientOrigin);
            using var start = await client.PostAsync("/user/external/Google/login", new FormUrlEncodedContent(new Dictionary<string, string>()));
            start.EnsureSuccessStatusCode();
            var challenge = await start.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            var query = QueryHelpers.ParseQuery(new Uri(challenge.GetProperty("url").GetString()).Query);
            using var callback = new HttpRequestMessage(HttpMethod.Get, QueryHelpers.AddQueryString("/signin-google?code=test", "state", query["state"].ToString()));
            callback.Headers.Add("Cookie", start.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
            using var denied = await client.SendAsync(callback);
            Assert.That(denied.Headers.Location.Query, Does.Contain("errorCode=1003"));
            Assert.That(denied.Headers.GetValues("Set-Cookie"), Has.None.StartsWith("__Host-BookActivity.Session="));
        }, web =>
        {
            web.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string>
            {
                ["ClientAddress"] = clientOrigin,
                ["AdminAddress"] = "https://admin.example",
                ["Authentication:Google:ClientId"] = "test",
                ["Authentication:Google:ClientSecret"] = "test"
            }));
            web.ConfigureServices(services => services.PostConfigure<PublicOAuthOptions>("Google", options => options.Backchannel = new HttpClient(backchannel)));
        });
    }

    [TestCase(false, false, true)]
    [TestCase(false, true, false)]
    [TestCase(true, false, false)]
    [TestCase(true, true, true)]
    public async Task LoginRequiresTheCorrectApplicationForTheRole(bool admin, bool adminOrigin, bool allowed)
    {
        await WithApi(async (client, services) =>
        {
            if (admin)
            {
                using var scope = services.CreateScope();
                var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
                var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
                await roles.CreateAsync(new AppRole { Name = RoleNamesConstants.Admin });
                await users.AddToRoleAsync(await users.FindByIdAsync(_currentUser.Id.ToString()), RoleNamesConstants.Admin);
            }

            if (adminOrigin)
            {
                client.DefaultRequestHeaders.Remove("Origin");
                client.DefaultRequestHeaders.Add("Origin", "http://localhost:3001");
            }

            var response = await client.PostAsJsonAsync("/user/authentication", new
            {
                email = "test@example.com",
                password = "ValidPassword123!"
            });
            var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            Assert.That(body.GetProperty("success").GetBoolean(), Is.EqualTo(allowed));
            Assert.That(response.Headers.Contains("Set-Cookie"), Is.EqualTo(allowed));
        }, builder => builder.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string>
        {
            ["AdminAddress"] = "http://localhost:3001"
        })));
    }
}
