using BookActivity.Api;
using BookActivity.Domain.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    [TestCase("Google")]
    [TestCase("Yandex")]
    public async Task ExternalLoginUsesPublicCallbackAndBindsTheProviderIdentity(string provider)
    {
        var backchannel = new ProviderBackchannel(provider);
        await WithApi(async (client, services) =>
        {
            var providers = await client.GetFromJsonAsync<string[]>("/user/external");
            Assert.That(providers, Is.EqualTo(new[] { provider }));
            Assert.That((await client.PostAsync($"/user/external/{provider}/link", null)).StatusCode,
                Is.EqualTo(HttpStatusCode.Unauthorized));

            async Task<HttpResponseMessage> Complete(string action, bool correlation = true, bool sendSession = true)
            {
                using var form = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["rememberMe"] = "true", ["returnTo"] = "/activeBooks"
                });
                using var start = await client.PostAsync($"/user/external/{provider}/{action}", form);
                start.EnsureSuccessStatusCode();
                var challenge = await start.Content.ReadFromJsonAsync<JsonElement>();
                var query = QueryHelpers.ParseQuery(new Uri(challenge.GetProperty("url").GetString()).Query);
                Assert.That(query["redirect_uri"].ToString(), Is.EqualTo(backchannel.Callback));
                Assert.That(query["code_challenge_method"].ToString(), Is.EqualTo("S256"));
                var path = new Uri(backchannel.Callback).AbsolutePath["/api".Length..];
                using var callback = new HttpRequestMessage(HttpMethod.Get,
                    QueryHelpers.AddQueryString(path + "?code=test", "state", query["state"].ToString()));
                if (correlation)
                {
                    var cookie = start.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
                    var session = sendSession && client.DefaultRequestHeaders.TryGetValues("Cookie", out var values)
                        ? values.Single() + "; " : "";
                    callback.Headers.Add("Cookie", session + cookie);
                }
                return await client.SendAsync(callback);
            }

            using var invalid = await Complete("login", false);
            Assert.That(invalid.Headers.Location.Query, Does.Contain("errorCode=1003"));
            Assert.That(backchannel.TokenRequests, Is.Zero);

            using var collision = await Complete("login");
            Assert.That(collision.Headers.Location.Query, Does.Contain("errorCode=1004"));
            Assert.That(collision.Headers.GetValues("Set-Cookie"), Has.None.StartsWith("__Host-BookActivity.Session="));

            await Login(client);
            using var expiredSession = await Complete("link", sendSession: false);
            Assert.That(expiredSession.Headers.Location.Query, Does.Contain("errorCode=1003"));
            using var linked = await Complete("link");
            Assert.That(linked.Headers.Location.AbsolutePath, Is.EqualTo("/settings"));
            Assert.That(linked.Headers.Location.Query, Does.Contain("external=success"));
            client.DefaultRequestHeaders.Remove("Cookie");
            backchannel.Email = null;
            using var returning = await Complete("login");
            Assert.That(returning.Headers.Location.Query, Does.Contain("external=success"));
            Assert.That(QueryHelpers.ParseQuery(returning.Headers.Location.Query)["returnTo"].ToString(), Is.EqualTo("/activeBooks"));
            var sessionCookie = returning.Headers.GetValues("Set-Cookie").Single(x => x.StartsWith("__Host-BookActivity.Session="));
            Assert.That(sessionCookie, Does.Contain("expires=").IgnoreCase);
            client.DefaultRequestHeaders.Add("Cookie", sessionCookie.Split(';')[0]);
            var current = await client.GetFromJsonAsync<JsonElement>("/user/getCurrentUser");
            Assert.That(current.GetProperty("result").GetProperty("id").GetGuid(), Is.EqualTo(_currentUser.Id));
            client.DefaultRequestHeaders.Remove("Cookie");

            backchannel.Key = "second-reader";
            using var missingEmail = await Complete("login");
            Assert.That(missingEmail.Headers.Location.Query, Does.Contain("errorCode=1003"));
            backchannel.Email = "reader@example.net";
            using var signup = await Complete("login");
            Assert.That(signup.Headers.Location.Query, Does.Contain("external=success"));
            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var reader = await users.FindByLoginAsync(provider, backchannel.Key);
            Assert.That(reader.Email, Is.EqualTo(backchannel.Email));
            Assert.That(await users.HasPasswordAsync(reader), Is.False);
            await users.SetLockoutEndDateAsync(reader, DateTimeOffset.UtcNow.AddMinutes(10));
            using var locked = await Complete("login");
            Assert.That(locked.Headers.Location.Query, Does.Contain("errorCode=1003"));
        }, web =>
        {
            web.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string>
            {
                ["Authentication:PublicApiUrl"] = "https://frontend.example/api",
                [$"Authentication:{provider}:ClientId"] = "test",
                [$"Authentication:{provider}:ClientSecret"] = "test"
            }));
            web.ConfigureServices(services => services.PostConfigure<PublicOAuthOptions>(provider,
                options => options.Backchannel = new HttpClient(backchannel)));
        });
    }
}
