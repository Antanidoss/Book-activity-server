using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data;
using BookActivity.Shared.Constants;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    private const string ForgotPath = "/user/password/forgot";
    private const string ResetPath = "/user/password/reset";
    private const string RecoveryEmail = "test@example.com";
    private const string NewPassword = "the new password 123";

    [Test]
    public async Task PasswordRecoveryEmailResetsOnceAndRevokesSessions()
    {
        var provider = new RecoveryMailBackchannel();
        await WithApi(async (client, services) =>
        {
            await Login(client);
            client.DefaultRequestHeaders.Host = "unexpected.example";
            using var forgot = await client.PostAsJsonAsync(ForgotPath, new
            {
                email = RecoveryEmail.ToUpperInvariant()
            });
            Assert.That(forgot.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            var mail = await provider.ReadAsync();
            Assert.That(mail.GetProperty("from").GetString(), Is.EqualTo("reader@example.test"));
            Assert.That(mail.GetProperty("to")[0].GetString(), Is.EqualTo(RecoveryEmail));
            var link = new Uri(mail.GetProperty("text").GetString().Split('\n').Single(line =>
                line.StartsWith("http", StringComparison.Ordinal)));
            Assert.That(link.GetLeftPart(UriPartial.Query), Is.EqualTo("http://localhost:3000/reset-password"));
            var fragment = QueryHelpers.ParseQuery(link.Fragment[1..]);
            Assert.That(Guid.Parse(fragment["userId"].ToString()), Is.EqualTo(_currentUser.Id));
            var token = fragment["token"].ToString();
            Assert.That(token, Is.Not.Empty);

            Task<HttpResponseMessage> Reset(Guid userId, string password) =>
                client.PostAsJsonAsync(ResetPath, new
                {
                    userId,
                    token,
                    password
                });

            await AssertRecoveryError(await Reset(Guid.NewGuid(), NewPassword), ApiErrorCode.InvalidPasswordResetLink);
            await AssertRecoveryError(await Reset(_currentUser.Id, "short"), ApiErrorCode.InvalidNewPassword);

            var results = await Task.WhenAll(Reset(_currentUser.Id, NewPassword), Reset(_currentUser.Id, NewPassword));
            Assert.That(results.Select(response => response.StatusCode),
                Is.EquivalentTo(new[] { HttpStatusCode.NoContent, HttpStatusCode.BadRequest }));
            await AssertRecoveryError(results.Single(r => r.StatusCode == HttpStatusCode.BadRequest),
                ApiErrorCode.InvalidPasswordResetLink);
            await AssertRecoveryError(await Reset(_currentUser.Id, NewPassword), ApiErrorCode.InvalidPasswordResetLink);
            Assert.That((await client.GetAsync("/user/getCurrentUser")).StatusCode,
                Is.EqualTo(HttpStatusCode.Unauthorized));

            client.DefaultRequestHeaders.Remove("Cookie");
            var oldLogin = await client.PostAsJsonAsync("/user/authentication", new
            {
                email = RecoveryEmail,
                password = "ValidPassword123!"
            });
            Assert.That(oldLogin.Headers.Contains("Set-Cookie"), Is.False);
            var newLogin = await client.PostAsJsonAsync("/user/authentication", new
            {
                email = RecoveryEmail,
                password = NewPassword
            });
            Assert.That(newLogin.Headers.Contains("Set-Cookie"), Is.True);

            var options = services.GetRequiredService<IOptionsMonitor<DataProtectionTokenProviderOptions>>();
            Assert.That(options.Get(PasswordRecoveryTokenProvider.ProviderName).TokenLifespan,
                Is.EqualTo(TimeSpan.FromMinutes(30)));
        }, provider.Configure);
    }

    [Test]
    public async Task PasswordRecoverySkipsUnknownExternalOnlyAndAdminAccounts()
    {
        var provider = new RecoveryMailBackchannel();
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
            var external = new AppUser("External", "external@example.com");
            Assert.That((await users.CreateAsync(external)).Succeeded, Is.True);
            Assert.That((await users.AddLoginAsync(external, new UserLoginInfo("Google", "external", "Google")))
                .Succeeded, Is.True);
            var admin = new AppUser("Administrator", "admin@example.com");
            Assert.That((await users.CreateAsync(admin, NewPassword)).Succeeded, Is.True);
            Assert.That((await roles.CreateAsync(new AppRole { Name = RoleNamesConstants.Admin })).Succeeded, Is.True);
            Assert.That((await users.AddToRoleAsync(admin, RoleNamesConstants.Admin)).Succeeded, Is.True);

            // A final eligible mailbox acts as a barrier for the single-reader delivery queue.
            foreach (var email in new[] { "unknown@example.com", external.Email, admin.Email, RecoveryEmail })
            {
                using var response = await client.PostAsJsonAsync(ForgotPath, new
                {
                    email
                });
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
                Assert.That(await response.Content.ReadAsStringAsync(), Is.Empty);
            }

            var mail = await provider.ReadAsync();
            Assert.That(mail.GetProperty("to")[0].GetString(), Is.EqualTo(RecoveryEmail));
            foreach (var account in new[] { external, admin })
            {
                var token = await users.GeneratePasswordResetTokenAsync(account);
                await AssertRecoveryError(await client.PostAsJsonAsync(ResetPath, new
                {
                    userId = account.Id,
                    token,
                    password = NewPassword
                }), ApiErrorCode.InvalidPasswordResetLink);
            }
        }, provider.Configure);
    }

    [Test]
    public async Task PasswordRecoveryRejectsExpiredLink()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = await users.FindByIdAsync(_currentUser.Id.ToString());
            var token = await users.GeneratePasswordResetTokenAsync(user);
            await AssertRecoveryError(await client.PostAsJsonAsync(ResetPath, new
            {
                userId = user.Id,
                token,
                password = NewPassword
            }), ApiErrorCode.InvalidPasswordResetLink);
        }, host => host.ConfigureServices(services =>
            services.PostConfigure<DataProtectionTokenProviderOptions>(PasswordRecoveryTokenProvider.ProviderName,
                options => options.TokenLifespan = TimeSpan.Zero)));
    }

    [Test]
    public async Task PasswordRecoveryValidatesInputAndSharesRateLimitWithLogin()
    {
        await WithApi(async (client, _) =>
        {
            await AssertRecoveryError(await client.PostAsJsonAsync(ForgotPath, new
            {
                email = "bad address"
            }),
                ApiErrorCode.InvalidRecoveryEmail);
            await AssertRecoveryError(await client.PostAsJsonAsync(ResetPath, new
            {
                userId = "bad"
            }),
                ApiErrorCode.InvalidPasswordResetLink);
            await AssertRecoveryError(await client.PostAsJsonAsync(ResetPath, new
            {
                userId = Guid.NewGuid(),
                token = "token"
            }), ApiErrorCode.InvalidNewPassword);

            for (var i = 0; i < 7; i++)
            {
                var email = i % 2 == 0 ? RecoveryEmail : "unknown@example.com";
                var response = await client.PostAsJsonAsync(ForgotPath, new
                {
                    email
                });
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
            }

            var limited = await client.PostAsJsonAsync(ResetPath, new
            {
            });
            Assert.That(limited.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
            var login = await client.PostAsJsonAsync("/user/authentication", new
            {
            });
            Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        }, host => host.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(
            new Dictionary<string, string> { ["PasswordRecovery:ApiKey"] = "", ["PasswordRecovery:From"] = "" })));
    }

    [Test]
    public async Task PasswordRecoveryRetriesTransientMailFailureWithIdenticalPayloadAndKey()
    {
        var provider = new RecoveryMailBackchannel(HttpStatusCode.ServiceUnavailable);
        await WithApi(async (client, _) =>
        {
            var response = await client.PostAsJsonAsync(ForgotPath, new
            {
                email = RecoveryEmail
            });
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            var original = await provider.ReadAsync();
            var retry = await provider.ReadAsync();
            Assert.That(JsonElement.DeepEquals(original, retry), Is.True);
            var keys = provider.IdempotencyKeys.ToArray();
            Assert.That(keys, Has.Length.EqualTo(2));
            Assert.That(keys[1], Is.EqualTo(keys[0]).And.Not.Empty);
        }, provider.Configure);
    }

    [Test]
    public async Task PasswordRecoveryWorkerContinuesAfterPermanentMailFailure()
    {
        var provider = new RecoveryMailBackchannel(HttpStatusCode.UnprocessableEntity);
        await WithApi(async (client, _) =>
        {
            for (var i = 0; i < 2; i++)
            {
                var response = await client.PostAsJsonAsync(ForgotPath, new
                {
                    email = RecoveryEmail
                });
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
                var mail = await provider.ReadAsync();
                Assert.That(mail.GetProperty("to")[0].GetString(), Is.EqualTo(RecoveryEmail));
            }

            Assert.That(provider.IdempotencyKeys.Distinct().Count(), Is.EqualTo(2));
        }, provider.Configure);
    }

    private static async Task AssertRecoveryError(HttpResponseMessage response, ApiErrorCode error)
    {
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.That(json.GetProperty("errorCode").GetInt32(), Is.EqualTo((int)error));
    }
}
