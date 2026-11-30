using Serilog;
using System.Net;
using System.Net.Http.Json;
using BookActivity.Api;
using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Net.WebSockets;
using System.Text;
using BookActivity.Domain.Interfaces.Hubs;
using BookActivity.Domain.Models.SendNotificationModels;
using BookActivity.Shared.Constants;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;

namespace BookActivity.Domain.Test;

public class SessionTests : BaseTest
{
    private async Task WithApi(Func<HttpClient, IServiceProvider, Task> action)
    {
        await WithServicesAsync(async (services, db) =>
        {
            var manager = services.GetRequiredService<UserManager<AppUser>>();
            var user = await manager.FindByIdAsync(_currentUser.Id.ToString());
            await manager.AddPasswordAsync(user, "ValidPassword123!");
            using var host = Host.CreateDefaultBuilder().UseSerilog()
                .ConfigureAppConfiguration(c => c.AddConfiguration(services.GetRequiredService<IConfiguration>()))
                .ConfigureWebHostDefaults(w => w.UseStartup<Startup>()
                    .UseSetting(WebHostDefaults.ApplicationKey, typeof(Startup).Assembly.FullName)
                    .UseUrls("http://127.0.0.1:0"))
                .Build();
            await host.StartAsync();
            try
            {
                var address = host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>().Addresses.Single();
                using var client = new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }) { BaseAddress = new Uri(address) };
                client.DefaultRequestHeaders.Add("Origin", "http://localhost:3000");
                await action(client, host.Services);
            }
            finally { await host.StopAsync(); }
        });
    }

    private static async Task<string> Login(HttpClient client, bool rememberMe = false)
    {
        var response = await client.PostAsJsonAsync("/user/authentication", new { email = "test@example.com", password = "ValidPassword123!", rememberMe });
        response.EnsureSuccessStatusCode();
        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("__Host-BookActivity.Session="));
        Assert.That(cookie, Does.Contain("httponly").IgnoreCase.And.Contain("secure").IgnoreCase);
        Assert.That(cookie.Contains("expires=", StringComparison.OrdinalIgnoreCase), Is.EqualTo(rememberMe));
        client.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
        return cookie.Split(';')[0];
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task CookieSessionAuthenticatesAndLogoutRevokesIt(bool rememberMe)
    {
        await WithApi(async (client, services) =>
        {
            Assert.That((await client.GetAsync("/user/getCurrentUser")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            var cookie = await Login(client, rememberMe);
            var options = services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(IdentityConstants.ApplicationScheme);
            var ticket = options.TicketDataFormat.Unprotect(cookie[(cookie.IndexOf('=') + 1)..]);
            Assert.That((ticket.Properties.ExpiresUtc - ticket.Properties.IssuedUtc)?.TotalMinutes,
                Is.EqualTo(rememberMe ? 10080 : 30).Within(1));
            Assert.That((await client.GetAsync("/user/getCurrentUser")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await client.DeleteAsync("/book/remove?bookId=" + Guid.NewGuid())).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That((await client.PostAsync("/user/logout", null)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            // Replay the old cookie, rather than accepting the browser's deletion cookie.
            Assert.That((await client.GetAsync("/user/getCurrentUser")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        });
    }

    [Test]
    public async Task ExpiredCookieDoesNotAuthenticate()
    {
        await WithApi(async (client, services) =>
        {
            var cookie = await Login(client);
            var options = services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(IdentityConstants.ApplicationScheme);
            var ticket = options.TicketDataFormat.Unprotect(cookie[(cookie.IndexOf('=') + 1)..]);
            ticket.Properties.ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(-1);
            client.DefaultRequestHeaders.Remove("Cookie");
            client.DefaultRequestHeaders.Add("Cookie", "__Host-BookActivity.Session=" + options.TicketDataFormat.Protect(ticket));
            Assert.That((await client.GetAsync("/user/getCurrentUser")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        });
    }

    [TestCase(null)]
    [TestCase("https://untrusted.example")]
    public async Task LoginRejectsUntrustedOrMissingOrigin(string origin)
    {
        await WithApi(async (client, services) =>
        {
            client.DefaultRequestHeaders.Remove("Origin");
            if (origin != null) client.DefaultRequestHeaders.Add("Origin", origin);
            Assert.That((await client.PostAsJsonAsync("/user/authentication", new { email = "test@example.com", password = "ValidPassword123!" })).StatusCode,
                Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    [Test]
    public async Task FailedPasswordsLockAccountAndDoNotDiscloseEmailExistence()
    {
        await WithApi(async (client, services) =>
        {
            var unknown = await (await client.PostAsJsonAsync("/user/authentication", new { email = "unknown@example.com", password = "wrong" })).Content.ReadAsStringAsync();
            for (var i = 0; i < 5; i++)
            {
                var wrong = await (await client.PostAsJsonAsync("/user/authentication", new { email = "test@example.com", password = "wrong" })).Content.ReadAsStringAsync();
                Assert.That(wrong, Is.EqualTo(unknown));
            }
            var locked = await client.PostAsJsonAsync("/user/authentication", new { email = "test@example.com", password = "ValidPassword123!" });
            Assert.That(await locked.Content.ReadAsStringAsync(), Is.EqualTo(unknown));
            Assert.That(locked.Headers.Contains("Set-Cookie"), Is.False);
        });
    }

    [Test]
    public async Task NotificationHubRequiresAuthentication()
    {
        await WithApi(async (client, services) =>
        {
            Assert.That((await client.PostAsync("/notificationsHub/negotiate?negotiateVersion=1", null)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            await Login(client);
            Assert.That((await client.PostAsync("/notificationsHub/negotiate?negotiateVersion=1", null)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });
    }

    [TestCase("{ notifications { items { id } } }")]
    [TestCase("{ activeBooks { items { id } } }")]
    [TestCase("{ bookNotes { items { id } } }")]
    public async Task PrivateGraphqlQueriesReportExpiredSession(string query)
    {
        await WithApi(async (client, services) =>
        {
            var response = await client.PostAsJsonAsync("/graphql", new { query });
            Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("UNAUTHENTICATED"));
        });
    }

    [Test]
    public async Task PublicProfileDoesNotNeedLoginOrAnAvatar()
    {
        await WithApi(async (client, services) =>
        {
            var response = await client.PostAsJsonAsync("/graphql", new { query = "{ userById(userId: \"" + _currentUser.Id + "\") { userName avatarDataBase64 activeBooks { id } } }" });
            var body = await response.Content.ReadAsStringAsync();
            Assert.That(body, Does.Contain("Test").And.Not.Contain("errors"));
        });
    }

    [Test]
    public async Task RemovingAdminRoleTakesEffectOnNextRequest()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = await users.FindByIdAsync(_currentUser.Id.ToString());
            await roles.CreateAsync(new AppRole { Name = RoleNamesConstants.Admin });
            await users.AddToRoleAsync(user, RoleNamesConstants.Admin);
            await Login(client);
            var current = await client.GetStringAsync("/user/getCurrentUser");
            Assert.That(current, Does.Contain(RoleNamesConstants.Admin));
            await users.RemoveFromRoleAsync(user, RoleNamesConstants.Admin);
            Assert.That((await client.DeleteAsync("/book/remove?bookId=" + Guid.NewGuid())).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    [Test]
    public async Task AccountEndpointsLimitRepeatedAttempts()
    {
        await WithApi(async (client, services) =>
        {
            for (var i = 0; i < 10; i++)
                await client.PostAsJsonAsync("/user/authentication", new { email = "missing@example.com", password = "wrong" });
            Assert.That((await client.PostAsJsonAsync("/user/authentication", new { email = "missing@example.com", password = "wrong" })).StatusCode,
                Is.EqualTo(HttpStatusCode.TooManyRequests));
        });
    }

    private static async Task<string> Receive(ClientWebSocket socket, CancellationToken token)
    {
        var buffer = new byte[8192];
        var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), token);
        return Encoding.UTF8.GetString(buffer, 0, result.Count);
    }

    [Test]
    public async Task NotificationsCannotBeSpoofedAndStopAfterLogoutEvenOnExistingSocket()
    {
        await WithApi(async (client, services) =>
        {
            var cookie = await Login(client);
            using var socket = new ClientWebSocket();
            socket.Options.SetRequestHeader("Origin", "http://localhost:3000");
            socket.Options.SetRequestHeader("Cookie", cookie);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await socket.ConnectAsync(new UriBuilder(client.BaseAddress) { Scheme = "ws", Path = "/notificationsHub" }.Uri, timeout.Token);
            await socket.SendAsync(Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}\u001e"), WebSocketMessageType.Text, true, timeout.Token);
            Assert.That(await Receive(socket, timeout.Token), Does.Contain("{}"));
            await socket.SendAsync(Encoding.UTF8.GetBytes("{\"type\":1,\"invocationId\":\"1\",\"target\":\"SetUserInfo\",\"arguments\":[\"fake\",\"" + Guid.NewGuid() + "\"]}\u001e"), WebSocketMessageType.Text, true, timeout.Token);
            Assert.That(await Receive(socket, timeout.Token), Does.Contain("error"));
            var hub = services.GetRequiredService<INotificationsHub>();
            var notification = new NotificationModel(Guid.NewGuid(), _currentUser.Id, "private");
            await hub.SendAsync(notification);
            Assert.That(await Receive(socket, timeout.Token), Does.Contain("private"));
            await client.PostAsync("/user/logout", null);
            await hub.SendAsync(notification);
            using var noDelivery = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
            Assert.CatchAsync<OperationCanceledException>(async () => await Receive(socket, noDelivery.Token));
        });
    }
}
