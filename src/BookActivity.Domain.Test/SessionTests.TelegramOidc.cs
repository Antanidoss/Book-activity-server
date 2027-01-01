using BookActivity.Domain.Models;
using BookActivity.Shared.Constants;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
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
    private const string AdminOrigin = "https://admin.example";
    private const string TelegramExternal = "/user/external/Telegram/";
    private const string RegisterTelegram = TelegramPath + "register";

    private async Task WithTelegramOidc(Func<HttpClient, IServiceProvider, TelegramOidcBackchannel, Task> run)
    {
        using var mock = new TelegramOidcBackchannel();
        await WithApi(async (client, services) =>
        {
            client.DefaultRequestHeaders.Remove("Origin");
            client.DefaultRequestHeaders.Add("Origin", "https://frontend.example");
            Assert.That(await client.GetFromJsonAsync<string[]>("/user/external"), Does.Contain("Telegram"));
            await run(client, services, mock);
        }, web =>
        {
            TelegramHost(web);
            web.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string>
            {
                ["ClientAddress"] = "https://frontend.example",
                ["AdminAddress"] = AdminOrigin,
                ["Authentication:PublicApiUrl"] = "",
                ["Authentication:Telegram:ClientId"] = TelegramOidcBackchannel.ClientId,
                ["Authentication:Telegram:ClientSecret"] = "secret"
            }));
            web.ConfigureServices(services => services.Configure<OpenIdConnectOptions>("Telegram",
                options => ((DelegatingHandler)options.BackchannelHttpHandler).InnerHandler = mock));
        });
    }

    private static async Task<HttpResponseMessage> Complete(HttpClient client, TelegramOidcBackchannel mock,
        string action = "login", bool cookies = true,
        bool remember = true, bool session = true, bool cancel = false)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["rememberMe"] = remember.ToString(),
            ["returnTo"] = "/activeBooks?filter=reading"
        });
        using var start = await client.PostAsync(TelegramExternal + action, form);
        start.EnsureSuccessStatusCode();
        var url = new Uri((await start.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("url").GetString());
        Assert.That(url.GetLeftPart(UriPartial.Path), Is.EqualTo(TelegramOidcBackchannel.Issuer + "/auth"));
        var query = QueryHelpers.ParseQuery(url.Query);
        Assert.That(query["redirect_uri"].ToString(), Is.EqualTo(TelegramOidcBackchannel.Callback));
        Assert.That(query["scope"].ToString().Split(' '), Is.EquivalentTo(new[] { "openid", "profile" }));
        Assert.That(query["response_type"].ToString(), Is.EqualTo("code"));
        Assert.That(query["code_challenge_method"].ToString(), Is.EqualTo("S256"));
        mock.Nonce = query["nonce"].Single();
        mock.Challenge = query["code_challenge"].Single();
        using var callback = new HttpRequestMessage(HttpMethod.Get, QueryHelpers.AddQueryString(
            cancel ? "/signin-telegram?error=access_denied" : "/signin-telegram?code=test",
            "state", query["state"].Single()));
        if (cookies)
        {
            var values = start.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]);
            if (session && client.DefaultRequestHeaders.TryGetValues("Cookie", out var current))
            {
                values = values.Concat(current);
            }

            callback.Headers.Add("Cookie", string.Join("; ", values));
        }

        return await client.SendAsync(callback);
    }

    [Test]
    public async Task TelegramWebRejectsAdminOriginAndRevokesElevatedSessions()
    {
        await WithTelegramOidc(async (client, services, mock) =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, TelegramExternal + "login");
            request.Headers.Add("Origin", AdminOrigin);
            using var forbidden = await client.SendAsync(request);
            Assert.That(forbidden.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(forbidden.Headers.Contains("Set-Cookie"), Is.False);

            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
            var reader = new AppUser("telegram_reader", null);
            await users.CreateAsync(reader);
            await users.AddLoginAsync(reader, new UserLoginInfo("Telegram", mock.Id.ToString(), "Telegram"));
            using var login = await Complete(client, mock);
            var cookie = login.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(SessionCookiePrefix));
            await roles.CreateAsync(new AppRole { Name = RoleNamesConstants.Admin });
            Assert.That((await users.AddToRoleAsync(reader, RoleNamesConstants.Admin)).Succeeded, Is.True);
            using var denied = await Complete(client, mock);
            Assert.That(denied.Headers.Location.Query, Does.Contain("errorCode=1003"));
            client.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
            using var elevated = await client.GetAsync("/user/getCurrentUser");
            Assert.That(elevated.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        });
    }

    [Test]
    public async Task TelegramWebLoginRejectsUntrustedTokensAndMissingCookies()
    {
        await WithTelegramOidc(async (client, services, mock) =>
        {
            using var noCookie = await Complete(client, mock, cookies: false);
            Assert.That(noCookie.Headers.Location.Query, Does.Contain("errorCode=1003"));
            using var cancelled = await Complete(client, mock, cancel: true);
            Assert.That(cancelled.Headers.Location.Query, Does.Contain("errorCode=1003"));
            Assert.That(mock.Exchanges, Is.Zero);

            foreach (var failure in new[] { "nonce", "audience", "issuer", "expired", "signature", "id" })
            {
                mock.Failure = failure;
                using var invalid = await Complete(client, mock);
                Assert.That(invalid.Headers.Location.Query, Does.Contain("errorCode=1003"), failure);
                Assert.That(invalid.Headers.GetValues("Set-Cookie"), Has.None.StartsWith(SessionCookiePrefix));
            }
        });
    }

    [Test]
    public async Task TelegramWebLoginSharesTheMiniAppIdentityAndRequiresExplicitRegistration()
    {
        await WithTelegramOidc(async (client, services, mock) =>
        {
            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();

            using var unknown = await Complete(client, mock);
            var location = unknown.Headers.Location;
            Assert.That(location.AbsolutePath, Is.EqualTo("/login"));
            var parameters = QueryHelpers.ParseQuery(location.Query);
            Assert.That(parameters["returnTo"].ToString(), Is.EqualTo("/activeBooks?filter=reading"));
            var nonce = parameters["telegramSignup"].Single();
            Assert.That(await users.FindByLoginAsync("Telegram", mock.Id.ToString()), Is.Null);
            Assert.That(unknown.Headers.GetValues("Set-Cookie"), Has.None.StartsWith(SessionCookiePrefix));
            var pending = unknown.Headers.GetValues("Set-Cookie")
                .Single(c => c.StartsWith("__Host-BookActivity.Pending="));
            Assert.That(pending, Does.Contain("httponly").IgnoreCase.And.Contain("secure").IgnoreCase);
            client.DefaultRequestHeaders.Add("Cookie", pending.Split(';')[0]);
            using var wrong = await client.PostAsJsonAsync(RegisterTelegram, new
            {
                nonce = "other"
            });
            Assert.That(wrong.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            using var created = await client.PostAsJsonAsync(RegisterTelegram, new
            {
                nonce
            });
            Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            var cookie = created.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(SessionCookiePrefix));
            Assert.That(cookie, Does.Contain("expires=").IgnoreCase);
            var reader = await users.FindByLoginAsync("Telegram", mock.Id.ToString());
            Assert.That(reader.Email, Is.Null);
            Assert.That(await users.FindByLoginAsync("Telegram", "9999999999999"), Is.Null);
            using var reused = await client.PostAsJsonAsync(RegisterTelegram, new
            {
                nonce
            });
            Assert.That(reused.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            client.DefaultRequestHeaders.Remove("Cookie");
            var launch = new
            {
                initData = SignedLaunch(mock.Id)
            };
            using var mini = await client.PostAsJsonAsync(TelegramPath + "login", launch);
            var result = await mini.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(result.GetProperty("linked").GetBoolean(), Is.True);
            using var returning = await Complete(client, mock, remember: false);
            Assert.That(returning.Headers.Location.Query, Does.Contain("external=success"));
            cookie = returning.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(SessionCookiePrefix));
            Assert.That(cookie, Does.Not.Contain("expires=").IgnoreCase);
            client.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
            var profile = await client.GetFromJsonAsync<JsonElement>("/user/getCurrentUser");
            Assert.That(profile.GetProperty("result").GetProperty("id").GetGuid(), Is.EqualTo(reader.Id));
            client.DefaultRequestHeaders.Remove("Cookie");
        });
    }

    [Test]
    public async Task TelegramWebLinkRequiresTheOriginalSessionAndAnAvailableIdentity()
    {
        await WithTelegramOidc(async (client, services, mock) =>
        {
            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();

            var reader = new AppUser("telegram_owner", null);
            Assert.That((await users.CreateAsync(reader)).Succeeded, Is.True);
            Assert.That((await users.AddLoginAsync(reader, new UserLoginInfo("Telegram", mock.Id.ToString(),
                "Telegram"))).Succeeded, Is.True);
            await Login(client);
            using var conflict = await Complete(client, mock, "link");
            Assert.That(conflict.Headers.Location.Query, Does.Contain("errorCode=1003"));
            mock.Id++;
            using var missing = await Complete(client, mock, "link", session: false);
            Assert.That(missing.Headers.Location.Query, Does.Contain("errorCode=1003"));
            using var linked = await Complete(client, mock, "link");
            Assert.That(linked.Headers.Location.AbsolutePath, Is.EqualTo("/settings"));
            Assert.That(linked.Headers.Location.Query, Does.Contain("external=success"));
            Assert.That((await users.FindByLoginAsync("Telegram", mock.Id.ToString())).Id, Is.EqualTo(_currentUser.Id));
            var linkable = await client.GetFromJsonAsync<string[]>("/user/external/linkable");
            Assert.That(linkable, Does.Not.Contain("Telegram"));
            using var recursive = await client.PostAsync(TelegramExternal + "telegram",
                new FormUrlEncodedContent(new Dictionary<string, string> { ["request"] = "test" }));
            Assert.That(recursive.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
    }
}
