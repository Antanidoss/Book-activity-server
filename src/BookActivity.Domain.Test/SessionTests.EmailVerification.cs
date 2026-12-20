using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using BookActivity.Domain.Models;
using BookActivity.Domain.Interfaces;
using BookActivity.Shared.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    private const string SignupCode = "/user/email/registration";
    private const string ChangeCode = "/user/email/change";
    private const string ConfirmChange = "/user/email/confirm";

    private static async Task<string> ReadCode(RecoveryMailBackchannel provider, string email)
    {
        var mail = await provider.ReadAsync();
        Assert.That(mail.GetProperty("to")[0].GetString(), Is.EqualTo(email));
        var code = Regex.Match(mail.GetProperty("text").GetString(), @"\b[0-9]{6}\b").Value;
        Assert.That(code, Has.Length.EqualTo(6));
        return code;
    }

    private static async Task<HttpResponseMessage> RegisterReader(HttpClient client, string email, string code,
        byte[] avatar = null)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent("reader_2026"), "nickname" },
            { new StringContent(email), "email" },
            { new StringContent("ValidPassword123!"), "password" },
            { new StringContent(code), "verificationCode" }
        };
        if (avatar != null)
        {
            var file = new ByteArrayContent(avatar);
            file.Headers.ContentType = new("image/jpeg");
            form.Add(file, "avatarImage", "photo.jpg");
        }

        return await client.PostAsync("/user/add", form);
    }

    [Test]
    public async Task RegistrationRejectsTruncatedAvatarWithoutConsumingCodeAndSavesThumbnail()
    {
        var mail = new RecoveryMailBackchannel();
        await WithApi(async (client, services) =>
        {
            const string email = "photo@example.org";
            (await client.PostAsJsonAsync(SignupCode, new
            {
                email
            })).EnsureSuccessStatusCode();
            var code = await ReadCode(mail, email);
            var jpeg = await File.ReadAllBytesAsync(
                Path.Combine(AppContext.BaseDirectory, "PostImages", "grayscale.jpg"));
            await AssertRecoveryError(await RegisterReader(client, email, code, jpeg[..(jpeg.Length / 2)]),
                ApiErrorCode.InvalidAvatar);
            await AssertRecoveryError(await RegisterReader(client, email, code, [.. jpeg[..24], 255, 217]),
                ApiErrorCode.InvalidAvatar);
            (await RegisterReader(client, email, code, jpeg)).EnsureSuccessStatusCode();
            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = await users.FindByEmailAsync(email);
            var png = StbImageNext.Decoders.PngDecoder.Decode(new MemoryStream(user.AvatarImage));
            Assert.That((png.Width, png.Height), Is.EqualTo((256, 256)));

            await Login(client);
            var mislabeled = new ByteArrayContent(jpeg) { Headers = { ContentType = new("image/png") } };
            using var form = new MultipartFormDataContent
            {
                { new StringContent("test_reader"), "nickname" },
                { mislabeled, "avatarImage", "bad.png" }
            };
            await AssertRecoveryError(await client.PutAsync("/user/update", form), ApiErrorCode.InvalidAvatar);
        }, mail.Configure);
    }

    [Test]
    public async Task OnlyCodeForRequestedAddressCreatesConfirmedReader()
    {
        var mail = new RecoveryMailBackchannel();
        await WithApi(async (client, services) =>
        {
            const string email = "new@example.org";
            Assert.That((await RegisterReader(client, email, "")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            (await client.PostAsJsonAsync(SignupCode, new
            {
                email
            })).EnsureSuccessStatusCode();
            var code = await ReadCode(mail, email);
            Assert.That((await client.PostAsJsonAsync(SignupCode, new
            {
                email
            })).StatusCode,
                Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That((await RegisterReader(client, "other@example.org", code)).StatusCode,
                Is.EqualTo(HttpStatusCode.BadRequest));
            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            Assert.That(await users.FindByEmailAsync(email), Is.Null);
            (await RegisterReader(client, email.ToUpperInvariant(), code)).EnsureSuccessStatusCode();
            Assert.That((await users.FindByEmailAsync(email)).EmailConfirmed, Is.True);
        }, mail.Configure);
    }

    [Test]
    public async Task ExpiredCodeCanBeReplacedWithoutReservingTheEmail()
    {
        var mail = new RecoveryMailBackchannel();
        await WithApi(async (client, services) =>
        {
            const string email = "expired@example.org";
            (await client.PostAsJsonAsync(SignupCode, new
            {
                email
            })).EnsureSuccessStatusCode();
            var expired = await ReadCode(mail, email);
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            await db.EmailChallenges.ExecuteUpdateAsync(update =>
                update.SetProperty(x => x.SentAt, DateTimeOffset.UtcNow.AddMinutes(-11)));
            await AssertRecoveryError(await RegisterReader(client, email, expired), ApiErrorCode.InvalidEmailCode);
            (await client.PostAsJsonAsync(SignupCode, new
            {
                email
            })).EnsureSuccessStatusCode();
            var current = await ReadCode(mail, email);
            (await RegisterReader(client, email, current)).EnsureSuccessStatusCode();
            Assert.That(await db.EmailChallenges.AnyAsync(), Is.False);
        }, mail.Configure);
    }

    [Test]
    public async Task InvalidTakenOrUndeliverableEmailCannotStartRegistration()
    {
        var mail = new RecoveryMailBackchannel(HttpStatusCode.UnprocessableEntity);
        await WithApi(async (client, _) =>
        {
            Task<HttpResponseMessage> Request(string email) => client.PostAsJsonAsync(SignupCode, new
            {
                email
            });
            await AssertRecoveryError(await Request("invalid"), ApiErrorCode.InvalidRecoveryEmail);
            await AssertRecoveryError(await Request(RecoveryEmail), ApiErrorCode.DuplicateAccount);
            await AssertRecoveryError(await Request("new@example.org"), ApiErrorCode.EmailDeliveryFailed);
        }, mail.Configure);
    }

    [Test]
    public async Task FiveWrongCodesInvalidateEvenTheRightOne()
    {
        var mail = new RecoveryMailBackchannel();
        await WithApi(async (client, _) =>
        {
            const string email = "limit@example.org";
            (await client.PostAsJsonAsync(SignupCode, new
            {
                email
            })).EnsureSuccessStatusCode();
            var code = await ReadCode(mail, email);
            for (var i = 0; i < 5; i++)
            {
                var wrong = code == "000000" ? "123456" : "000000";
                Assert.That((await RegisterReader(client, email, wrong)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            }

            Assert.That((await RegisterReader(client, email, code)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        }, mail.Configure);
    }

    [Test]
    public async Task AddressIsRecheckedAfterSendingAndCanOnlyBeClaimedOnce()
    {
        var mail = new RecoveryMailBackchannel();
        await WithApi(async (client, services) =>
        {
            const string email = "race@example.org";
            await Login(client);
            (await client.PostAsJsonAsync(ChangeCode, new
            {
                email,
                password = "ValidPassword123!"
            }))
                .EnsureSuccessStatusCode();
            var change = await ReadCode(mail, email);
            (await client.PostAsJsonAsync(SignupCode, new
            {
                email
            })).EnsureSuccessStatusCode();
            var signup = await ReadCode(mail, email);
            var responses = await Task.WhenAll(RegisterReader(client, email, signup),
                client.PostAsJsonAsync(ConfirmChange, new
                {
                    email,
                    code = change
                }));
            Assert.That(responses.Count(result => result.IsSuccessStatusCode), Is.EqualTo(1));
            await AssertRecoveryError(responses.Single(result => !result.IsSuccessStatusCode),
                ApiErrorCode.DuplicateAccount);
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            Assert.That(await db.Users.CountAsync(x => x.Email == email), Is.EqualTo(1));
        }, mail.Configure);
    }

    [Test]
    public async Task ChangingEmailRequiresPasswordAndBoundCodeAndRevokesSession()
    {
        var mail = new RecoveryMailBackchannel();
        await WithApi(async (client, services) =>
        {
            const string email = "changed@example.org";
            var input = new
            {
                email,
                password = "ValidPassword123!"
            };
            Assert.That((await client.PostAsJsonAsync(ChangeCode, input)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            await Login(client);
            Assert.That((await client.PostAsJsonAsync(ChangeCode, new
            {
                email,
                password = "wrong"
            })).StatusCode,
                Is.EqualTo(HttpStatusCode.BadRequest));
            (await client.PostAsJsonAsync(ChangeCode, input)).EnsureSuccessStatusCode();
            var code = await ReadCode(mail, email);
            Assert.That((await RegisterReader(client, email, code)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            Assert.That(await users.FindByEmailAsync(email), Is.Null);
            (await client.PostAsJsonAsync(ConfirmChange, new
            {
                email,
                code
            })).EnsureSuccessStatusCode();
            var notice = await mail.ReadAsync();
            Assert.That(notice.GetProperty("to")[0].GetString(), Is.EqualTo(RecoveryEmail));
            var reader = await users.FindByEmailAsync(email);
            Assert.That(reader.Id, Is.EqualTo(_currentUser.Id));
            Assert.That(reader.EmailConfirmed, Is.True);
            Assert.That(await users.FindByEmailAsync(RecoveryEmail), Is.Null);
            Assert.That((await client.GetAsync("/user/getCurrentUser")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        }, mail.Configure);
    }
}
