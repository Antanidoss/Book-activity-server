using BookActivity.Api;
using BookActivity.Domain.Commands.AppUserCommands;
using BookActivity.Domain.Models;
using BookActivity.Shared.Constants;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    private const string TelegramToken = "fake-bot-token";
    private const string TelegramPath = "/user/telegram/";
    private const string SessionCookiePrefix = "__Host-BookActivity.Session=";

    private static void TelegramHost(IWebHostBuilder web)
    {
        web.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string>
        {
            ["Telegram:BotToken"] = TelegramToken,
            ["Telegram:BotUsername"] = ""
        }));
    }

    private static string SignedLaunch(long id, int minutes = 0)
    {
        var user = JsonSerializer.Serialize(new
        {
            id,
            username = "reader",
            first_name = "A+B & C"
        });
        var date = DateTimeOffset.UtcNow.AddMinutes(minutes).ToUnixTimeSeconds();
        var key = HMACSHA256.HashData("WebAppData"u8, Encoding.UTF8.GetBytes(TelegramToken));
        var data = $"auth_date={date}\nquery_id=ABC\nuser={user}";
        var hash = Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data)));
        return $"user={Uri.EscapeDataString(user)}&query_id=ABC&hash={hash}&auth_date={date}";
    }

    [TestCase("Google")]
    [TestCase("Yandex")]
    public async Task TelegramBrowserLoginRequiresExistingProviderAndExplicitConfirmation(string provider)
    {
        var external = new ProviderBackchannel(provider, "https://localhost:5001");
        await WithApi(async (client, services) =>
        {
            var launch = new
            {
                initData = SignedLaunch(5000000001)
            };
            using var guest = await client.PostAsJsonAsync(TelegramPath + "login", launch);
            var data = await guest.Content.ReadFromJsonAsync<JsonElement>();
            var ticket = data.GetProperty("browserRequest").GetString();
            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();

            var browserSession = await Login(client);

            async Task<HttpResponseMessage> Complete()
            {
                using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["request"] = ticket });
                using var start = await client.PostAsync($"/user/external/{provider}/telegram", form);
                var challenge = await start.Content.ReadFromJsonAsync<JsonElement>();
                var query = QueryHelpers.ParseQuery(new Uri(challenge.GetProperty("url").GetString()).Query);
                using var callback = new HttpRequestMessage(HttpMethod.Get, QueryHelpers.AddQueryString(
                    "/signin-" + provider.ToLowerInvariant() + "?code=test", "state", query["state"].ToString()));
                var correlation = start.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
                callback.Headers.Add("Cookie", $"{browserSession}; {correlation}");
                return await client.SendAsync(callback);
            }

            var original = ticket;
            ticket = "invalid";
            using var tampered = await Complete();
            Assert.That(tampered.Headers.Location.Query, Does.Contain("errorCode=1003"));
            ticket = original;
            external.Email = "unknown@example.org";
            using var unknown = await Complete();
            Assert.That(unknown.Headers.Location.Query, Does.Contain("errorCode=1004"));
            Assert.That(await users.FindByEmailAsync(external.Email), Is.Null);
            var reader = new AppUser("linked_reader", "linked@example.net") { EmailConfirmed = true };
            Assert.That((await users.CreateAsync(reader)).Succeeded, Is.True);
            Assert.That((await users.AddLoginAsync(reader, new(provider, external.Key, provider))).Succeeded, Is.True);
            using var response = await Complete();
            Assert.That(response.Headers.Location.AbsolutePath, Is.EqualTo("/telegram"));
            var cookies = response.Headers.GetValues("Set-Cookie");
            Assert.That(cookies, Has.None.StartsWith("__Host-BookActivity.Session="));
            var pending = cookies.Single(c => c.StartsWith("__Host-BookActivity.Pending="));
            client.DefaultRequestHeaders.Remove("Cookie");
            client.DefaultRequestHeaders.Add("Cookie", $"{browserSession}; {pending.Split(';')[0]}");
            var nonce = QueryHelpers.ParseQuery(response.Headers.Location.Query)["confirm"].Single();
            var path = TelegramPath + "browser";
            using var preview = await client.PostAsJsonAsync(path, new
            {
                nonce
            });
            var info = await preview.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(info.GetProperty("userName").GetString(), Is.EqualTo(reader.UserName));
            Assert.That(info.GetProperty("telegram").GetString(), Is.EqualTo("@reader (5000000001)"));
            using var wrong = await client.PostAsJsonAsync(path, new
            {
                nonce = "wrong",
                confirm = true
            });
            Assert.That(wrong.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await users.FindByLoginAsync("Telegram", "5000000001"), Is.Null);
            using var confirmed = await client.PostAsJsonAsync(path, new
            {
                nonce,
                confirm = true
            });
            Assert.That(confirmed.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That((await users.FindByLoginAsync("Telegram", "5000000001")).Id, Is.EqualTo(reader.Id));
            var current = await client.GetFromJsonAsync<JsonElement>("/user/getCurrentUser");
            Assert.That(current.GetProperty("result").GetProperty("id").GetGuid(), Is.EqualTo(_currentUser.Id));
            client.DefaultRequestHeaders.Remove("Cookie");
            using var login = await client.PostAsJsonAsync(TelegramPath + "login", launch);
            Assert.That(login.Headers.GetValues("Set-Cookie"), Has.Some.StartsWith("__Host-BookActivity.Session="));
        }, web =>
        {
            TelegramHost(web);
            web.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string>
            {
                ["Authentication:PublicApiUrl"] = "https://localhost:5001",
                [$"Authentication:{provider}:ClientId"] = "test",
                [$"Authentication:{provider}:ClientSecret"] = "test"
            }));
            web.ConfigureServices(services => services.PostConfigure<PublicOAuthOptions>(provider,
                options => options.Backchannel = new HttpClient(external)));
        });
    }

    [Test]
    public async Task TelegramRequiresValidRecentLaunchAndExplicitLink()
    {
        await WithApi(async (client, _) =>
        {
            var launch = SignedLaunch(42);
            foreach (var invalid in new[] { launch.Replace("ABC", "ABC2"), launch + "&user=42",
                SignedLaunch(42, -16), SignedLaunch(42, 2), SignedLaunch(-1), "hash=xyz" })
            {
                using var rejected = await client.PostAsJsonAsync(TelegramPath + "login", new
                {
                    initData = invalid
                });
                Assert.That(rejected.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
                Assert.That((await rejected.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetInt32(),
                    Is.EqualTo(1003));
            }

            using var guest = await client.PostAsJsonAsync(TelegramPath + "link", new
            {
                initData = launch
            });
            Assert.That(guest.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            await Login(client);
            using var unknown = await client.PostAsJsonAsync(TelegramPath + "login", new
            {
                initData = launch
            });
            Assert.That((await unknown.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("linked").GetBoolean(), Is.False);
            Assert.That(unknown.Headers.GetValues("Set-Cookie"), Has.Some.StartsWith("__Host-BookActivity.Session=;"));
        }, TelegramHost);
    }

    [Test]
    public async Task TelegramSignupRequiresExplicitChoiceAndCreatesOnePasswordlessReader()
    {
        await WithApi(async (client, services) =>
        {
            const string path = TelegramPath + "login";
            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var initData = SignedLaunch(7351);
            using var guest = await client.PostAsJsonAsync(path, new
            {
                initData
            });
            var firstLaunch = await guest.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(firstLaunch.GetProperty("linked").GetBoolean(), Is.False);
            Assert.That(await users.FindByLoginAsync("Telegram", "7351"), Is.Null);

            foreach (var invalid in new[] { SignedLaunch(7351, -16), initData.Replace("ABC", "DEF") })
            {
                using var rejected = await client.PostAsJsonAsync(path, new
                {
                    initData = invalid,
                    createAccount = true
                });
                Assert.That(rejected.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            }

            Assert.That(await users.FindByLoginAsync("Telegram", "7351"), Is.Null);

            using var signup = await client.PostAsJsonAsync(path, new
            {
                initData,
                createAccount = true
            });
            signup.EnsureSuccessStatusCode();
            var result = await signup.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(result.GetProperty("linked").GetBoolean(), Is.True);
            var reader = await users.FindByLoginAsync("Telegram", "7351");
            Assert.That(reader, Is.Not.Null);
            Assert.That(reader.Email, Is.Null);
            Assert.That(reader.EmailConfirmed, Is.False);
            Assert.That(reader.UserName, Does.Match("^reader_[a-f0-9]{12}$"));
            Assert.That(await users.HasPasswordAsync(reader), Is.False);
            Assert.That((await users.UpdateAsync(reader)).Succeeded, Is.True);
            var cookie = signup.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(SessionCookiePrefix));
            client.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
            var current = (await client.GetFromJsonAsync<JsonElement>("/user/getCurrentUser")).GetProperty("result");
            Assert.That(current.GetProperty("id").GetGuid(), Is.EqualTo(reader.Id));
            Assert.That(current.GetProperty("registrationSession").GetBoolean(), Is.True);
            using var unlink = await client.PostAsync(TelegramPath + "unlink", null);
            Assert.That((await unlink.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetInt32(),
                Is.EqualTo(1017));
            client.DefaultRequestHeaders.Remove("Cookie");
            foreach (var createAccount in new[] { true, false })
            {
                using var login = await client.PostAsJsonAsync(path, new
                {
                    initData,
                    createAccount
                });
                Assert.That(login.Headers.GetValues("Set-Cookie"), Has.Some.StartsWith(SessionCookiePrefix));
                Assert.That((await users.FindByLoginAsync("Telegram", "7351")).Id, Is.EqualTo(reader.Id));
            }
        }, TelegramHost);
    }

    [TestCase("signup", 49)]
    [TestCase("link", 168)]
    [TestCase("login", 168)]
    public async Task TelegramSessionLastsOneDayFromActivityButAtMostOneWeek(string flow, int expiresAfterHours)
    {
        const string origin = "https://reader.example";
        var clock = new Mock<TimeProvider>();
        var start = DateTimeOffset.UtcNow;
        var now = start;
        clock.Setup(c => c.GetUtcNow()).Returns(() => now);
        await WithApi(async (client, _) =>
        {
            void AcceptSession(HttpResponseMessage response)
            {
                response.EnsureSuccessStatusCode();
                var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(SessionCookiePrefix));
                Assert.That(cookie, Does.Not.Contain("expires=").IgnoreCase);
                client.DefaultRequestHeaders.Remove("Cookie");
                client.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
            }

            client.DefaultRequestHeaders.Remove("Origin");
            client.DefaultRequestHeaders.Add("Origin", origin);
            var initData = SignedLaunch(7353);
            if (flow == "link")
            {
                await Login(client);
                now = start.AddMinutes(4);
            }
            else if (flow == "login")
            {
                using var signup = await client.PostAsJsonAsync(TelegramPath + "login",
                    new
                    {
                        initData,
                        createAccount = true
                    });
                signup.EnsureSuccessStatusCode();
            }

            const string current = "/user/getCurrentUser";
            var action = flow == "link" ? "link" : "login";
            using var session = await client.PostAsJsonAsync(TelegramPath + action, new
            {
                initData,
                createAccount = flow == "signup"
            });
            AcceptSession(session);

            if (flow == "signup")
            {
                now = start.AddHours(1);
                await CheckBackgroundRequests(client);
            }

            now = start.AddHours(2);
            using var activity = await client.GetAsync(TelegramPath + "settings");
            AcceptSession(activity);

            now = start.AddHours(25);
            using var sameOrigin = new HttpRequestMessage(HttpMethod.Get, current);
            client.DefaultRequestHeaders.Remove("Origin");
            sameOrigin.Headers.Add("Sec-Fetch-Site", "same-origin");
            using var resumed = await client.SendAsync(sameOrigin);
            AcceptSession(resumed);
            client.DefaultRequestHeaders.Add("Origin", origin);

            if (flow != "link")
            {
                using var change = await client.PostAsJsonAsync(ChangeCode, new
                {
                    email = "new@example.org"
                });
                await AssertRecoveryError(change, ApiErrorCode.RecentLoginRequired);
            }

            while (now.AddHours(24) < start.AddHours(expiresAfterHours))
            {
                now = now.AddHours(21);
                using var next = await client.GetAsync(current);
                AcceptSession(next);
            }

            now = start.AddHours(expiresAfterHours).AddSeconds(-2);
            using var last = await client.GetAsync(current);
            last.EnsureSuccessStatusCode();

            // Replay the same cookie, ignoring any renewal from the previous request.
            now = start.AddHours(expiresAfterHours).AddSeconds(1);
            using var expired = await client.GetAsync(current);
            Assert.That(expired.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        }, web =>
        {
            TelegramHost(web);
            web.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string>
            {
                ["ClientAddress"] = origin + ":443/"
            }));
            web.ConfigureServices(services =>
            {
                services.AddSingleton(clock.Object);
                services.PostConfigure<SecurityStampValidatorOptions>(options => options.TimeProvider = clock.Object);
                services.PostConfigure<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme,
                    options => options.TimeProvider = clock.Object);
            });
        });
    }

    private static async Task CheckBackgroundRequests(HttpClient client)
    {
        static void Check(HttpResponseMessage response)
        {
            using (response)
            {
                response.EnsureSuccessStatusCode();
                Assert.That(response.Headers.Contains("Set-Cookie"), Is.False,
                    response.RequestMessage.RequestUri.ToString());
            }
        }

        Check(await client.GetAsync("/api/stories"));
        Check(await client.PostAsync("/notificationsHub/negotiate", null));
        Check(await client.GetAsync("/api/feed/memory"));
        Check(await client.PostAsJsonAsync("/api/feed/views", Array.Empty<object>()));
        Check(await client.PostAsJsonAsync("/graphql", new
        {
            query = "{ notifications { totalCount } }"
        }));

        using var foreign = new HttpRequestMessage(HttpMethod.Get, "/user/getCurrentUser");
        foreign.Headers.Add("Origin", "https://untrusted.example");
        Check(await client.SendAsync(foreign));
    }

    [Test]
    public async Task TelegramConcurrentSignupStartsTwoSessionsForOneReader()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var before = await users.Users.CountAsync();
            var signup = new
            {
                initData = SignedLaunch(7352),
                createAccount = true
            };
            const string path = TelegramPath + "login";
            var responses = await Task.WhenAll(
                client.PostAsJsonAsync(path, signup),
                client.PostAsJsonAsync(path, signup));
            var reader = await users.FindByLoginAsync("Telegram", "7352");
            Assert.That(reader, Is.Not.Null);
            Assert.That(await users.Users.CountAsync(), Is.EqualTo(before + 1));
            foreach (var response in responses)
            {
                using var login = response.EnsureSuccessStatusCode();
                var cookie = login.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(SessionCookiePrefix));
                using var request = new HttpRequestMessage(HttpMethod.Get, "/user/getCurrentUser");
                request.Headers.Add("Cookie", cookie.Split(';')[0]);
                using var session = await client.SendAsync(request);
                var current = await session.Content.ReadFromJsonAsync<JsonElement>();
                Assert.That(current.GetProperty("result").GetProperty("id").GetGuid(), Is.EqualTo(reader.Id));
            }
        }, TelegramHost);
    }

    [Test]
    public async Task TelegramSignupKeepsIdentityEmailAndPasswordValidation()
    {
        await WithApi(async (_, services) =>
        {
            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var invalid = await users.CreateAsync(new AppUser("bad_address", "invalid"));
            var duplicate = await users.CreateAsync(new AppUser("duplicate_address", "TEST@example.com"));
            var password = await users.CreateAsync(new AppUser("no_address", null), "ValidPassword123!");
            var nickname = await users.CreateAsync(new AppUser("!", null));
            Assert.That(invalid.Errors.Select(e => e.Code), Does.Contain("InvalidEmail"));
            Assert.That(duplicate.Errors.Select(e => e.Code), Does.Contain("DuplicateEmail"));
            Assert.That(password.Errors.Select(e => e.Code), Does.Contain("InvalidEmail"));
            Assert.That(nickname.Errors.Select(e => e.Code), Does.Contain("InvalidUserName"));
        }, TelegramHost);
    }

    [Test]
    public async Task TelegramRejectsStaleSessionAndForeignIdentity()
    {
        await WithApi(async (client, services) =>
        {
            await Login(client);
            using var scope = services.CreateScope();
            var sender = scope.ServiceProvider.GetRequiredService<ISender>();
            using var changedSession = await client.PostAsJsonAsync(TelegramPath + "link", new
            {
                initData = SignedLaunch(41),
                userId = Guid.NewGuid()
            });
            Assert.That(changedSession.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var stale = await sender.Send(new TelegramLogin(SignedLaunch(41), _currentUser.Id,
                DateTimeOffset.UtcNow.AddMinutes(-6)));
            Assert.That(stale.Error, Is.EqualTo(ApiErrorCode.RecentLoginRequired));

            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var other = new AppUser("other_reader", "other@example.net") { EmailConfirmed = true };
            Assert.That((await users.CreateAsync(other)).Succeeded, Is.True);
            Assert.That((await users.AddLoginAsync(other, new UserLoginInfo("Telegram", "42", "Telegram"))).Succeeded,
                Is.True);
            var response = await client.PostAsJsonAsync(TelegramPath + "link", new
            {
                initData = SignedLaunch(42)
            });
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That((await users.FindByLoginAsync("Telegram", "42")).Id, Is.EqualTo(other.Id));
            var settings = await client.GetFromJsonAsync<JsonElement>(TelegramPath + "settings");
            Assert.That(settings.GetProperty("linked").GetBoolean(), Is.False);
        }, TelegramHost);
    }

    [Test]
    public async Task TelegramRejectsAdminOriginAndDoesNotSignInAnElevatedReader()
    {
        await WithApi(async (client, services) =>
        {
            var launch = new
            {
                initData = SignedLaunch(50)
            };
            await Login(client);
            using var linked = await client.PostAsJsonAsync(TelegramPath + "link", launch);
            linked.EnsureSuccessStatusCode();
            var session = linked.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(SessionCookiePrefix));
            client.DefaultRequestHeaders.Remove("Cookie");
            client.DefaultRequestHeaders.Remove("Origin");
            client.DefaultRequestHeaders.Add("Origin", "http://localhost:3001");
            using var forbidden = await client.PostAsJsonAsync(TelegramPath + "login", launch);
            Assert.That(forbidden.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(forbidden.Headers.Contains("Set-Cookie"), Is.False);

            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
            await roles.CreateAsync(new AppRole { Name = RoleNamesConstants.Admin });
            var owner = await users.FindByLoginAsync("Telegram", "50");
            await users.AddToRoleAsync(owner, RoleNamesConstants.Admin);
            client.DefaultRequestHeaders.Remove("Origin");
            client.DefaultRequestHeaders.Add("Origin", "http://localhost:3000");
            using var denied = await client.PostAsJsonAsync(TelegramPath + "login", launch);
            Assert.That(denied.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(denied.Headers.Contains("Set-Cookie"), Is.False);

            client.DefaultRequestHeaders.Add("Cookie", session.Split(';')[0]);
            using var elevated = await client.GetAsync("/user/getCurrentUser");
            Assert.That(elevated.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        }, web =>
        {
            TelegramHost(web);
            web.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string>
            {
                ["AdminAddress"] = "http://localhost:3001"
            }));
        });
    }

    [Test]
    public async Task TelegramLoginAndPreferencesAreBoundToTheLinkedReader()
    {
        await WithApi(async (client, _) =>
        {
            const string settings = TelegramPath + "settings";
            var launch = new
            {
                initData = SignedLaunch(5000000001)
            };
            var prefs = new
            {
                notifications = true,
                reminders = false,
                weekly = true
            };
            await Login(client);
            Assert.That((await client.PutAsJsonAsync(settings, prefs)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            using var link = await client.PostAsJsonAsync(TelegramPath + "link", launch);
            link.EnsureSuccessStatusCode();
            var linked = link.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(SessionCookiePrefix));
            client.DefaultRequestHeaders.Remove("Cookie");
            client.DefaultRequestHeaders.Add("Cookie", linked.Split(';')[0]);
            var defaults = await client.GetFromJsonAsync<JsonElement>(settings);
            Assert.That(defaults.GetProperty("linked").GetBoolean(), Is.True);
            Assert.That(defaults.GetProperty("telegramId").GetString(), Is.EqualTo("5000000001"));
            Assert.That(defaults.GetProperty("notifications").GetBoolean(), Is.False);
            (await client.PutAsJsonAsync(settings, prefs)).EnsureSuccessStatusCode();
            var other = await client.PostAsJsonAsync(TelegramPath + "link", new
            {
                initData = SignedLaunch(55)
            });
            Assert.That(other.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            using var logout = await client.PostAsync("/user/logout", null);
            logout.EnsureSuccessStatusCode();
            using var signedOut = await client.GetAsync(settings);
            Assert.That(signedOut.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            client.DefaultRequestHeaders.Remove("Cookie");

            using var login = await client.PostAsJsonAsync(TelegramPath + "login", launch);
            Assert.That((await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("linked").GetBoolean(), Is.True);
            var cookie = login.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("__Host-BookActivity.Session="));
            client.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
            var current = await client.GetFromJsonAsync<JsonElement>("/user/getCurrentUser");
            Assert.That(current.GetProperty("result").GetProperty("id").GetGuid(), Is.EqualTo(_currentUser.Id));
            var saved = await client.GetFromJsonAsync<JsonElement>(settings);
            Assert.That(saved.GetProperty("weekly").GetBoolean(), Is.True);
            Assert.That(saved.GetProperty("reminders").GetBoolean(), Is.False);
            (await client.PostAsync(TelegramPath + "unlink", null)).EnsureSuccessStatusCode();
            Assert.That((await client.GetAsync(settings)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            client.DefaultRequestHeaders.Remove("Cookie");
            using var unlinked = await client.PostAsJsonAsync(TelegramPath + "login", launch);
            Assert.That((await unlinked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("linked").GetBoolean(), Is.False);
            await Login(client);
            Assert.That((await client.GetFromJsonAsync<JsonElement>(settings)).GetProperty("weekly").GetBoolean(), Is.False);
        }, TelegramHost);
    }
}
