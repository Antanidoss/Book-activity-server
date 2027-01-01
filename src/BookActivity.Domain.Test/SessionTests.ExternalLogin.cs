using BookActivity.Api;
using BookActivity.Domain.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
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
    [Test]
    public async Task GuestCannotLinkProvider()
    {
        await WithApi(async (client, _) =>
        {
            Assert.That((await client.GetAsync("/user/external/linkable")).StatusCode,
                Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await client.PostAsync("/user/external/Google/link", null)).StatusCode,
                Is.EqualTo(HttpStatusCode.Unauthorized));
        });
    }

    [TestCase("Google", null)]
    [TestCase("Yandex", null)]
    [TestCase("Google", "https://api.example/custom")]
    public async Task ExternalLoginUsesPublicCallbackAndBindsTheProviderIdentity(string provider, string apiOverride)
    {
        const string clientOrigin = "https://frontend.example";
        const string linkablePath = "/user/external/linkable";
        var otherProvider = provider == "Google" ? "Yandex" : "Google";
        var mail = new RecoveryMailBackchannel();
        var backchannel = new ProviderBackchannel(provider, apiOverride ?? clientOrigin + "/api");
        await WithApi(async (client, services) =>
        {
            client.DefaultRequestHeaders.Remove("Origin");
            client.DefaultRequestHeaders.Add("Origin", clientOrigin);
            var providers = await client.GetFromJsonAsync<string[]>("/user/external");
            Assert.That(providers, Is.EquivalentTo(new[] { provider, otherProvider }));

            async Task<HttpResponseMessage> Complete(string action, bool correlation = true, bool sendSession = true)
            {
                using var form = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["rememberMe"] = "true",
                    ["returnTo"] = "/activeBooks"
                });
                using var start = await client.PostAsync($"/user/external/{provider}/{action}", form);
                start.EnsureSuccessStatusCode();
                var challenge = await start.Content.ReadFromJsonAsync<JsonElement>();
                var query = QueryHelpers.ParseQuery(new Uri(challenge.GetProperty("url").GetString()).Query);
                Assert.That(query["redirect_uri"].ToString(), Is.EqualTo(backchannel.Callback));
                Assert.That(query["code_challenge_method"].ToString(), Is.EqualTo("S256"));
                var path = "/signin-" + provider.ToLowerInvariant();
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
            Assert.That(await client.GetFromJsonAsync<string[]>(linkablePath), Is.EquivalentTo(providers));
            using var expiredSession = await Complete("link", sendSession: false);
            Assert.That(expiredSession.Headers.Location.Query, Does.Contain("errorCode=1003"));
            using var linked = await Complete("link");
            Assert.That(linked.Headers.Location.AbsolutePath, Is.EqualTo("/settings"));
            Assert.That(linked.Headers.Location.Query, Does.Contain("external=success"));
            Assert.That(await client.GetFromJsonAsync<string[]>(linkablePath), Is.EqualTo(new[] { otherProvider }));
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
            Assert.That(current.GetProperty("result").GetProperty("registrationSession").GetBoolean(), Is.False);
            client.DefaultRequestHeaders.Remove("Cookie");

            backchannel.Key = "second-reader";
            using var missingEmail = await Complete("login");
            Assert.That(missingEmail.Headers.Location.Query, Does.Contain("errorCode=1003"));
            backchannel.Email = "reader@example.net";
            using var signup = await Complete("login");
            HttpResponseMessage completed = signup;
            if (provider == "Yandex")
            {
                Assert.That(signup.Headers.Location.Query, Does.Contain("errorCode=1014"));
                Assert.That(signup.Headers.GetValues("Set-Cookie"), Has.None.StartsWith("__Host-BookActivity.Session="));
                var pending = signup.Headers.GetValues("Set-Cookie").Single(x => x.StartsWith("__Host-BookActivity.Pending="));
                client.DefaultRequestHeaders.Add("Cookie", pending.Split(';')[0]);
                (await client.PostAsJsonAsync("/user/email/yandex", new
                {
                })).EnsureSuccessStatusCode();
                var code = await ReadCode(mail, backchannel.Email);
                completed = await client.PostAsJsonAsync("/user/email/yandex", new
                {
                    code
                });
                completed.EnsureSuccessStatusCode();
                client.DefaultRequestHeaders.Remove("Cookie");
            }
            else
            {
                Assert.That(signup.Headers.Location.Query, Does.Contain("external=success"));
            }

            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var reader = await users.FindByLoginAsync(provider, backchannel.Key);
            Assert.That(reader.Email, Is.EqualTo(backchannel.Email));
            Assert.That(await users.HasPasswordAsync(reader), Is.False);
            Assert.That(reader.EmailConfirmed, Is.True);
            var signupCookie = completed.Headers.GetValues("Set-Cookie")
                .Single(value => value.StartsWith("__Host-BookActivity.Session="));
            client.DefaultRequestHeaders.Add("Cookie", signupCookie.Split(';')[0]);
            current = await client.GetFromJsonAsync<JsonElement>("/user/getCurrentUser");
            Assert.That(current.GetProperty("result").GetProperty("registrationSession").GetBoolean(), Is.True);
            Assert.That(await client.GetFromJsonAsync<string[]>(linkablePath), Is.EqualTo(new[] { otherProvider }));
            var unlink = $"/user/external/{provider}/unlink";
            using var last = await client.PostAsync(unlink, null);
            Assert.That(last.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That((await last.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetInt32(),
                Is.EqualTo(1017));
            const string newEmail = "replacement@example.net";
            (await client.PostAsJsonAsync(ChangeCode, new
            {
                email = newEmail
            })).EnsureSuccessStatusCode();
            var changeCode = await ReadCode(mail, newEmail);
            (await client.PostAsJsonAsync(ConfirmChange, new
            {
                email = newEmail,
                code = changeCode
            }))
                .EnsureSuccessStatusCode();
            Assert.That((await mail.ReadAsync()).GetProperty("to")[0].GetString(), Is.EqualTo(backchannel.Email));
            await scope.ServiceProvider.GetRequiredService<BookActivity.Domain.Interfaces.IDbContext>()
                .Entry(reader).ReloadAsync();
            Assert.That(reader.Email, Is.EqualTo(newEmail));
            var secondLogin = new UserLoginInfo(otherProvider, "other-account", otherProvider);
            Assert.That((await users.AddLoginAsync(reader, secondLogin)).Succeeded, Is.True);
            client.DefaultRequestHeaders.Remove("Cookie");
            using var resumed = await Complete("login");
            var resumedSession = resumed.Headers.GetValues("Set-Cookie")
                .Single(value => value.StartsWith("__Host-BookActivity.Session="));
            client.DefaultRequestHeaders.Add("Cookie", resumedSession.Split(';')[0]);
            current = await client.GetFromJsonAsync<JsonElement>("/user/getCurrentUser");
            Assert.That(current.GetProperty("result").GetProperty("registrationSession").GetBoolean(), Is.False);
            Assert.That(await client.GetFromJsonAsync<string[]>(linkablePath), Is.Empty);
            Assert.That(await client.GetFromJsonAsync<string[]>("/user/external"), Is.EquivalentTo(providers));
            using var removed = await client.PostAsync($"/user/external/{otherProvider}/unlink", null);
            Assert.That(removed.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That((await client.GetAsync(linkablePath)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(await users.FindByLoginAsync(otherProvider, secondLogin.ProviderKey), Is.Null);
            client.DefaultRequestHeaders.Remove("Cookie");
            await scope.ServiceProvider.GetRequiredService<BookActivity.Domain.Interfaces.IDbContext>()
                .Entry(reader).ReloadAsync();
            var lockout = await users.SetLockoutEndDateAsync(reader, DateTimeOffset.UtcNow.AddMinutes(10));
            Assert.That(lockout.Succeeded, Is.True);
            using var locked = await Complete("login");
            Assert.That(locked.Headers.Location.Query, Does.Contain("errorCode=1003"));
        }, web =>
        {
            mail.Configure(web);
            web.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string>
            {
                ["ClientAddress"] = clientOrigin,
                ["Authentication:PublicApiUrl"] = apiOverride,
                [$"Authentication:{provider}:ClientId"] = "test",
                [$"Authentication:{provider}:ClientSecret"] = "test",
                [$"Authentication:{otherProvider}:ClientId"] = "test",
                [$"Authentication:{otherProvider}:ClientSecret"] = "test"
            }));
            web.ConfigureServices(services => services.PostConfigure<PublicOAuthOptions>(provider,
                options => options.Backchannel = new HttpClient(backchannel)));
        });
    }

    [TestCase("https", "localhost:5123", true)]
    [TestCase("https", "example.org", false)]
    [TestCase("http", "localhost:5123", false)]
    public async Task LocalOAuthCallbackUsesOnlyTheDirectHttpsLoopbackAddress(string scheme, string host, bool allowed)
    {
        await WithApi(async (_, services) =>
        {
            using var scope = services.CreateScope();
            var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            context.Request.Scheme = scheme;
            context.Request.Host = new HostString(host);
            using var body = new MemoryStream();
            context.Response.Body = body;

            if (!allowed)
            {
                Assert.ThrowsAsync<InvalidOperationException>(() => context.ChallengeAsync("Google"));
                return;
            }

            await context.ChallengeAsync("Google");
            body.Position = 0;
            using var response = await JsonDocument.ParseAsync(body);
            var query = QueryHelpers.ParseQuery(new Uri(response.RootElement.GetProperty("url").GetString()).Query);
            Assert.That(query["redirect_uri"].ToString(), Is.EqualTo("https://localhost:5123/signin-google"));
        }, web => web.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
            new Dictionary<string, string>
            {
                ["ClientAddress"] = "http://localhost:3000",
                ["Authentication:Google:ClientId"] = "test",
                ["Authentication:Google:ClientSecret"] = "test"
            })));
    }
}
