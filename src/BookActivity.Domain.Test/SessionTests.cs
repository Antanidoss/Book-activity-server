using Microsoft.EntityFrameworkCore;
using Serilog;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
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
using BookActivity.Domain.Commands.Feed;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models.SendNotificationModels;
using BookActivity.Shared.Constants;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;

namespace BookActivity.Domain.Test;

public partial class SessionTests : BaseTest
{
    [Test]
    public async Task PublicDiscussionBoundsResponseAndIncludesEachAvatarOnce()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var user = await db.Users.SingleAsync(u => u.Id == _currentUser.Id);
            user.AvatarImage = new byte[128 * 1024];
            var post = new Post { UserId = user.Id, Content = "[]" };
            db.Posts.Add(post);
            db.PostComments.AddRange(Enumerable.Range(0, 50).Select(i =>
                new PostComment { PostId = post.Id, UserId = user.Id, Text = $"Comment {i}" }));
            await db.SaveChangesAsync();

            var url = $"/api/feed/posts/{post.Id}/comments";
            var bytes = await client.GetByteArrayAsync(url);
            TestContext.Progress.WriteLine($"First discussion page: {bytes.Length} bytes");
            Assert.That(bytes.Length, Is.LessThan(200 * 1024));
            var first = System.Text.Json.JsonSerializer.Deserialize<PostCommentItem[]>(bytes,
                System.Text.Json.JsonSerializerOptions.Web);
            Assert.That(first, Has.Length.EqualTo(20));
            Assert.That(first.Count(c => c.AvatarDataBase64 != null), Is.EqualTo(1));
            var last = await db.PostComments.Where(c => c.PostId == post.Id)
                .OrderBy(c => c.TimeOfCreation).ThenBy(c => c.Id).Select(c => c.Id).LastAsync();
            var page = await client.GetFromJsonAsync<PostCommentPage>($"{url}?skip=20&focus={last}");
            Assert.That(page.TotalCount, Is.EqualTo(50));
            Assert.That(page.Focused.Id, Is.EqualTo(last));
            Assert.That(page.Items, Has.Count.EqualTo(20));
            Assert.That(page.Items.Select(c => c.Id).Intersect(first.Select(c => c.Id)), Is.Empty);
            Assert.That(page.Focused.AvatarDataBase64, Is.Null);
            Assert.That((await client.GetAsync($"{url}?skip=-1")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            user.AvatarImage = new byte[1024 * 1024];
            await db.SaveChangesAsync();
            Assert.That((await client.GetByteArrayAsync(url)).Length, Is.LessThan(20 * 1024));

            await Login(client);
            var created = await client.PostAsJsonAsync(url, new
            {
                text = "New reply",
                parentId = first[0].Id
            });
            created.EnsureSuccessStatusCode();
            var body = await created.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            var id = body.GetProperty("id").GetGuid();
            var withReply = await client.GetFromJsonAsync<PostCommentPage>($"{url}?skip=0&focus={id}");
            Assert.That(withReply.Focused.ParentId, Is.EqualTo(first[0].Id));
            Assert.That(withReply.TotalCount, Is.EqualTo(51));
        });
    }

    [TestCase(true, 5)]
    [TestCase(false, 1)]
    [TestCase(true, 0)]
    public async Task FeedCoverAndBodyImagesCanBePublishedIndependently(bool withCover, int count)
    {
        await WithApi(async (client, _) =>
        {
            await Login(client);
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent("Illustrated post"), "title");
            var parts = new List<object> { new { text = "Introduction" } };
            var directory = Path.Combine(AppContext.BaseDirectory, "PostImages");
            var jpeg = await File.ReadAllBytesAsync(Path.Combine(directory, "grayscale.jpg"));
            for (var index = 0; index < count; index++)
            {
                parts.Add(new
                {
                    imageIndex = index
                });
                parts.Add(new
                {
                    text = $"Paragraph {index}"
                });
                form.Add(new ByteArrayContent(jpeg), "images", $"photo-{index}.jpg");
            }

            var content = System.Text.Json.JsonSerializer.Serialize(parts);
            form.Add(new StringContent(content), "content");
            if (withCover)
                form.Add(new ByteArrayContent(await File.ReadAllBytesAsync(Path.Combine(directory, "6000x4200.png"))),
                    "cover", "cover.png");

            using var created = await client.PostAsync("/api/feed/posts", form);
            Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await created.Content.ReadAsStringAsync());
            var feed = await client.GetFromJsonAsync<System.Text.Json.JsonElement[]>("/api/feed/guest");
            var post = feed.Single(item => item.GetProperty("title").GetString() == "Illustrated post");
            Assert.That(post.GetProperty("imageCount").GetInt32(), Is.EqualTo(count));
            Assert.That(post.GetProperty("hasCover").GetBoolean(), Is.EqualTo(withCover));
            var url = $"/api/feed/posts/{post.GetProperty("id").GetGuid()}/images/";
            using var cover = await client.GetAsync($"/api/feed/posts/{post.GetProperty("id").GetGuid()}/cover");
            Assert.That(cover.StatusCode, Is.EqualTo(withCover ? HttpStatusCode.OK : HttpStatusCode.NotFound));
            if (withCover)
                Assert.That(cover.Content.Headers.ContentType.MediaType, Is.EqualTo("image/png"));

            for (var index = 0; index < count; index++)
            {
                using var illustration = await client.GetAsync(url + index);
                Assert.That(illustration.Content.Headers.ContentType.MediaType, Is.EqualTo("image/jpeg"));
            }

            Assert.That(post.GetProperty("content").GetString(), Is.EqualTo(content));
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task PostPublishesWithOptionalExcerptAndLosslessImages(bool addPreview)
    {
        await WithApi(async (client, _) =>
        {
            await Login(client);
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent("  Reading  "), "title");
            if (addPreview)
                form.Add(new StringContent("My introduction"), "preview");
            form.Add(new StringContent("""[{"text":"Full text"},{"imageIndex":0},{"imageIndex":1},{"imageIndex":2}]"""), "content");
            var png = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "PostImages", "6000x4200.png"));
            form.Add(new ByteArrayContent(png), "images", "first.png");
            var jpeg = await File.ReadAllBytesAsync(
                Path.Combine(AppContext.BaseDirectory, "PostImages", "grayscale.jpg"));
            form.Add(new ByteArrayContent(jpeg), "images", "second.jpg");

            var progressive = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "PostImages", "progressive.jpg"));
            form.Add(new ByteArrayContent(progressive), "images", "progressive.jpg");

            using var check = new MultipartFormDataContent { { new ByteArrayContent(jpeg), "image", "photo.jpg" } };
            using var valid = await client.PostAsync("/api/feed/posts/validate-image", check);
            Assert.That(valid.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            using var progressiveCheck = new MultipartFormDataContent { { new ByteArrayContent(progressive), "image", "progressive.jpg" } };
            using var validProgressive = await client.PostAsync("/api/feed/posts/validate-image", progressiveCheck);
            Assert.That(validProgressive.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            using var pngCheck = new MultipartFormDataContent { { new ByteArrayContent(png), "image", "photo.png" } };
            using var validLarge = await client.PostAsync("/api/feed/posts/validate-image", pngCheck);
            Assert.That(validLarge.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            foreach (var (data, error) in new[] { (new byte[50], PostError.ImageFormat), (png[..45], PostError.DamagedImage) })
            {
                using var invalidImage = new MultipartFormDataContent { { new ByteArrayContent(data), "image", "photo.jpg" } };
                using var invalidResponse = await client.PostAsync("/api/feed/posts/validate-image", invalidImage);
                Assert.That(invalidResponse.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
                var details = await invalidResponse.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
                Assert.That(details.GetProperty("errorCode").GetInt32(), Is.EqualTo((int)error));
            }

            using var created = await client.PostAsync("/api/feed/posts", form);
            Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await created.Content.ReadAsStringAsync());
            var feed = await client.GetFromJsonAsync<System.Text.Json.JsonElement[]>("/api/feed/guest");
            var card = feed.Single(item => item.GetProperty("title").GetString() == "Reading");
            Assert.That(card.GetProperty("content").GetString(), Does.Contain("Full text"));
            Assert.That(card.GetProperty("preview").GetString(), Is.EqualTo(addPreview ? "My introduction" : null));
            Assert.That(card.GetProperty("hasCover").GetBoolean(), Is.False);
            Assert.That(card.GetProperty("imageCount").GetInt32(), Is.EqualTo(3));
            var id = card.GetProperty("id").GetGuid();
            var imageUrl = $"/api/feed/posts/{id}/images/1";
            using var image = await client.GetAsync(imageUrl);
            Assert.That(image.Content.Headers.ContentType.MediaType, Is.EqualTo("image/jpeg"));
            var optimizedJpeg = await image.Content.ReadAsByteArrayAsync();
            Assert.That(optimizedJpeg.Length, Is.LessThan(jpeg.Length));
            Assert.That(Encoding.Latin1.GetString(optimizedJpeg), Does.Contain("metadata"));
            var exifLength = System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(4)) - 2;
            Assert.That(optimizedJpeg.AsSpan().IndexOf(jpeg.AsSpan(6, exifLength)), Is.GreaterThanOrEqualTo(0));
            Assert.That(await client.GetByteArrayAsync($"/api/feed/posts/{id}/images/2"), Is.EqualTo(progressive));
            var originalPhoto = StbImageNext.Decoders.JpgDecoder.Decode(new MemoryStream(jpeg));
            var savedPhoto = StbImageNext.Decoders.JpgDecoder.Decode(new MemoryStream(optimizedJpeg));
            Assert.That(savedPhoto.Data.AsSpan().SequenceEqual(originalPhoto.Data), Is.True);
            var optimizedPng = await client.GetByteArrayAsync($"/api/feed/posts/{id}/images/0");
            Assert.That(optimizedPng.Length, Is.LessThan(png.Length));
            var originalPng = StbImageNext.Decoders.PngDecoder.Decode(new MemoryStream(png));
            var savedPng = StbImageNext.Decoders.PngDecoder.Decode(new MemoryStream(optimizedPng));
            Assert.That((savedPng.Width, savedPng.Height), Is.EqualTo((6000, 4200)));
            Assert.That(savedPng.Data.AsSpan().SequenceEqual(originalPng.Data), Is.True);
            var page = await client.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/feed/post/{id}");
            Assert.That(page.GetProperty("content").GetString(), Does.Contain("Full text"));

            using var deleted = await client.DeleteAsync($"/api/feed/posts/{id}");
            Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That((await client.GetAsync(imageUrl)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            using var invalid = new MultipartFormDataContent
            {
                { new StringContent("Reading"), "title" },
                { new StringContent("Preview"), "preview" },
                { new StringContent("""[{"text":"Body"},{"imageIndex":0}]"""), "content" },

                { new ByteArrayContent([0xff, 0xd8, 0xff, 0xff, 0xd9]), "images", "invalid.jpg" }
            };
            using var rejected = await client.PostAsync("/api/feed/posts", invalid);
            Assert.That(rejected.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await rejected.Content.ReadAsStringAsync(), Does.Contain("\"errorCode\":4011"));
        });
    }

    [Test]
    public async Task CategoryWithNullCharacterReturnsStableClientError()
    {
        await WithApi(async (client, services) =>
        {
            var guest = await client.PostAsJsonAsync("/category/add", new
            {
                title = "bad\0title"
            });
            Assert.That(guest.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
            var user = await users.FindByIdAsync(_currentUser.Id.ToString());
            await roles.CreateAsync(new AppRole { Name = RoleNamesConstants.Admin });
            await users.AddToRoleAsync(user, RoleNamesConstants.Admin);
            await Login(client);
            var response = await client.PostAsJsonAsync("/category/add", new
            {
                title = "bad\0title"
            });
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            Assert.That(body.GetProperty("errorCode").GetInt32(), Is.EqualTo(4006));
        });
    }

    [Test]
    public async Task AdminAddingAuthorWithLongNameGetsStableClientError()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
            var user = await users.FindByIdAsync(_currentUser.Id.ToString());
            await roles.CreateAsync(new AppRole { Name = RoleNamesConstants.Admin });
            await users.AddToRoleAsync(user, RoleNamesConstants.Admin);
            await Login(client);
            var response = await client.PostAsJsonAsync("/author/add", new
            {
                firstName = new string('a', 51),
                surname = "Valid"
            });
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            Assert.That(body.GetProperty("errorCode").GetInt32(), Is.EqualTo(4004));
        });
    }

    [Test]
    public async Task StatisticByDayValidatesDate()
    {
        await WithApi(async (client, _) =>
        {
            using var assertions = Assert.EnterMultipleScope();
            foreach (var (query, expected) in new[]
            {
                ("?day=9999-12-31", HttpStatusCode.BadRequest),
                ("?day=not-a-date", HttpStatusCode.BadRequest),
                ("", HttpStatusCode.BadRequest),
                ("?day=0001-01-01", HttpStatusCode.OK),
                ("?day=9999-12-30", HttpStatusCode.OK)
            })
            {
                var separator = query.Length == 0 ? "?" : "&";
                using var response = await client.GetAsync(
                    $"/activeBookStatistic/getActiveBooksStatisticByDay{query}{separator}userId={_currentUser.Id}");
                Assert.That(response.StatusCode, Is.EqualTo(expected), query + " " + await response.Content.ReadAsStringAsync());
            }
        });
    }

    private async Task WithApi(Func<HttpClient, IServiceProvider, Task> action,
        Action<IWebHostBuilder> configure = null)
    {
        await WithServicesAsync(async (services, db) =>
        {
            var manager = services.GetRequiredService<UserManager<AppUser>>();
            var user = await manager.FindByIdAsync(_currentUser.Id.ToString());
            if (!await manager.HasPasswordAsync(user))
            {
                await manager.AddPasswordAsync(user, "ValidPassword123!");
            }

            using var host = Host.CreateDefaultBuilder().UseEnvironment("Testing").UseSerilog()
                .ConfigureAppConfiguration(c => c.AddConfiguration(services.GetRequiredService<IConfiguration>()))
                .ConfigureWebHostDefaults(w =>
                {
                    w.UseStartup<Startup>()
                        .ConfigureAppConfiguration(config => config.AddInMemoryCollection(
                            new Dictionary<string, string> { ["GoogleBooks:ApiKey"] = "" }))
                        .UseSetting(WebHostDefaults.ApplicationKey, typeof(Startup).Assembly.FullName)
                        .UseUrls("http://127.0.0.1:0");
                    configure?.Invoke(w);
                })
                .Build();
            await host.StartAsync();
            try
            {
                var address = host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>().Addresses.Single();
                using var client = new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }) { BaseAddress = new Uri(address) };
                client.DefaultRequestHeaders.Add("Origin", "http://localhost:3000");
                await action(client, host.Services);
            }
            finally
            {
                await host.StopAsync();
            }
        });
    }

    private static async Task<string> Login(HttpClient client, bool rememberMe = false)
    {
        var response = await client.PostAsJsonAsync("/user/authentication", new
        {
            email = "test@example.com",
            password = "ValidPassword123!",
            rememberMe
        });
        response.EnsureSuccessStatusCode();
        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("__Host-BookActivity.Session="));
        Assert.That(cookie, Does.Contain("httponly").IgnoreCase.And.Contain("secure").IgnoreCase);
        Assert.That(cookie.Contains("expires=", StringComparison.OrdinalIgnoreCase), Is.EqualTo(rememberMe));
        client.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
        return cookie.Split(';')[0];
    }

    [Test]
    public async Task DuplicateRegistrationAndInvalidLoginReturnNumericCodes()
    {
        await WithApi(async (client, services) =>
        {
            using var form = new MultipartFormDataContent
            {
                { new StringContent("Reader"), "name" },
                { new StringContent("reader_new"), "nickname" },
                { new StringContent("test@example.com"), "email" },
                { new StringContent("ValidPassword123!"), "password" }
            };
            var registration = await client.PostAsync("/user/add", form);
            Assert.That(registration.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            using var registrationJson = System.Text.Json.JsonDocument.Parse(await registration.Content.ReadAsStringAsync());
            Assert.That(registrationJson.RootElement.GetProperty("errorCode").GetInt32(), Is.EqualTo(1001));

            var login = await client.PostAsJsonAsync("/user/authentication", new
            {
                email = "test@example.com",
                password = "wrong"
            });
            using var loginJson = System.Text.Json.JsonDocument.Parse(await login.Content.ReadAsStringAsync());
            Assert.That(loginJson.RootElement.GetProperty("errorCode").GetInt32(), Is.EqualTo(1002));
        });
    }

    [Test]
    public async Task RegistrationRequiresUniqueNicknameAndAllowsEmptyNames()
    {
        var mail = new RecoveryMailBackchannel();
        await WithApi(async (client, _) =>
        {
            async Task<HttpResponseMessage> Register(string nickname, string email)
            {
                (await client.PostAsJsonAsync(SignupCode, new
                {
                    email
                })).EnsureSuccessStatusCode();
                using var form = new MultipartFormDataContent
                {
                    { new StringContent(await ReadCode(mail, email)), "verificationCode" },
                    { new StringContent(nickname), "nickname" },
                    { new StringContent(email), "email" },
                    { new StringContent("ValidPassword123!"), "password" }
                };
                return await client.PostAsync("/user/add", form);
            }

            using var missing = await Register("", "missing@example.com");
            Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var missingJson = await missing.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            Assert.That(missingJson.GetProperty("errorCode").GetInt32(), Is.EqualTo(1006));
            using var created = await Register("new_reader", "new@example.com");
            Assert.That(created.IsSuccessStatusCode, Is.True, await created.Content.ReadAsStringAsync());
            using var duplicate = await Register("NEW_READER", "another@example.com");
            Assert.That(duplicate.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var duplicateJson = await duplicate.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            Assert.That(duplicateJson.GetProperty("errorCode").GetInt32(), Is.EqualTo(1005));
        }, mail.Configure);
    }

    [Test]
    public async Task ProfileUpdateSavesNicknameAndOptionalNames()
    {
        await WithApi(async (client, services) =>
        {
            await Login(client);
            using var form = new MultipartFormDataContent
            {
                { new StringContent("updated_nick"), "nickname" },
                { new StringContent("Alex"), "name" },
                { new StringContent("Reader"), "lastName" }
            };
            using var response = await client.PutAsync("/user/update", form);
            Assert.That(response.IsSuccessStatusCode, Is.True, await response.Content.ReadAsStringAsync());
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var user = await db.Users.SingleAsync(u => u.Id == _currentUser.Id);
            Assert.That(user.UserName, Is.EqualTo("updated_nick"));
            Assert.That(user.FirstName, Is.EqualTo("Alex"));
            Assert.That(user.LastName, Is.EqualTo("Reader"));
        });
    }

    [Test]
    public async Task AdminUpdatesBookFromJson()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
            var user = await users.FindByIdAsync(_currentUser.Id.ToString());
            await roles.CreateAsync(new AppRole { Name = RoleNamesConstants.Admin });
            await users.AddToRoleAsync(user, RoleNamesConstants.Admin);
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var id = book.Id;
            await Login(client);
            var response = await client.PutAsJsonAsync("/book/update", new
            {
                bookId = id,
                title = "Changed",
                description = "Updated"
            });
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
            db.ClearChangeTracker();
            Assert.That((await db.Books.SingleAsync(b => b.Id == id)).Title, Is.EqualTo("Changed"));
        });
    }

    [Test]
    public async Task AdminUpdatingMissingBookReturnsClientError()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
            var user = await users.FindByIdAsync(_currentUser.Id.ToString());
            await roles.CreateAsync(new AppRole { Name = RoleNamesConstants.Admin });
            await users.AddToRoleAsync(user, RoleNamesConstants.Admin);
            await Login(client);

            var response = await client.PutAsJsonAsync("/book/update", new
            {
                bookId = Guid.NewGuid(),
                title = "Changed"
            });

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("Book not found"));
        });
    }

    [Test]
    public async Task InvalidBookNoteReturnsStableErrorCode()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            await Login(client);

            using var assertions = Assert.EnterMultipleScope();
            foreach (var value in new[] { null, "", "   ", "oversized" })
            {
                using var response = await client.PostAsJsonAsync("/bookNote/add", new
                {
                    activeBookId = active.Id,
                    note = value == "oversized" ? new string('x', 3001) : value,
                    isQuote = true
                });
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
                var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
                Assert.That(body.GetProperty("errorCode").GetInt32(), Is.EqualTo(4002), value);
                Assert.That(await db.BookNotes.CountAsync(), Is.Zero);
            }
        });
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
            using var current = await client.GetAsync("/user/getCurrentUser");
            Assert.That(current.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(current.Headers.Contains("Set-Cookie"), Is.False);
            Assert.That((await client.DeleteAsync("/book/remove?bookId=" + Guid.NewGuid())).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That((await client.PostAsync("/user/logout", null)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            // Replay the old cookie, rather than accepting the browser's deletion cookie.
            Assert.That((await client.GetAsync("/user/getCurrentUser")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        });
    }

    [Test]
    public async Task CookieSurvivesRestartWithOnlyPostgresShared()
    {
        var directories = Directory.CreateTempSubdirectory();
        try
        {
            string cookie = null;
            await WithApi(async (client, _) => cookie = await Login(client, rememberMe: true),
                host => host.UseSetting("DataProtectionKeyPath", Path.Combine(directories.FullName, "first")));

            await WithApi(async (client, _) =>
            {
                client.DefaultRequestHeaders.Add("Cookie", cookie);
                using var response = await client.GetAsync("/user/getCurrentUser");
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }, host => host.UseSetting("DataProtectionKeyPath", Path.Combine(directories.FullName, "second")));
        }
        finally
        {
            directories.Delete(recursive: true);
        }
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
            if (origin != null)
                client.DefaultRequestHeaders.Add("Origin", origin);
            Assert.That((await client.PostAsJsonAsync("/user/authentication", new
            {
                email = "test@example.com",
                password = "ValidPassword123!"
            })).StatusCode,
                Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    [Test]
    public async Task FailedPasswordsLockAccountAndDoNotDiscloseEmailExistence()
    {
        await WithApi(async (client, services) =>
        {
            var unknown = await (await client.PostAsJsonAsync("/user/authentication", new
            {
                email = "unknown@example.com",
                password = "wrong"
            })).Content.ReadAsStringAsync();
            using var json = System.Text.Json.JsonDocument.Parse(unknown);
            Assert.That(json.RootElement.GetProperty("success").GetBoolean(), Is.False);
            Assert.That(json.RootElement.GetProperty("errorCode").GetInt32(), Is.EqualTo(1002));
            Assert.That(json.RootElement.GetProperty("errorMessage").GetString(), Is.Not.Null);

            for (var i = 0; i < 5; i++)
            {
                var wrong = await (await client.PostAsJsonAsync("/user/authentication", new
                {
                    email = "test@example.com",
                    password = "wrong"
                })).Content.ReadAsStringAsync();
                Assert.That(wrong, Is.EqualTo(unknown));
            }

            var locked = await client.PostAsJsonAsync("/user/authentication", new
            {
                email = "test@example.com",
                password = "ValidPassword123!"
            });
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

    [Test]
    public async Task PrivateGraphqlQueriesReportExpiredSession()
    {
        await WithApi(async (client, services) =>
        {
            using var assertions = Assert.EnterMultipleScope();
            foreach (var field in new[] { "notifications", "activeBooks", "bookNotes" })
            {
                using var response = await client.PostAsJsonAsync("/graphql", new
                {
                    query = $"{{ {field} {{ items {{ id }} }} }}"
                });
                Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("UNAUTHENTICATED"), field);
            }
        });
    }

    [Test]
    public async Task PublicProfileDoesNotNeedLoginOrAnAvatar()
    {
        await WithApi(async (client, services) =>
        {
            var response = await client.PostAsJsonAsync("/graphql", new
            {
                query = "{ userById(userId: \"" + _currentUser.Id + "\") { userName avatarDataBase64 activeBooks { id } } }"
            });
            var body = await response.Content.ReadAsStringAsync();
            Assert.That(body, Does.Contain("Test").And.Not.Contain("errors"));
        });
    }

    [Test]
    public async Task CookieRefreshReadsProfileAndMembershipOnceAndRejectsLockout()
    {
        await WithApi(async (client, services) =>
        {
            await Login(client);
            using var scope = services.CreateScope();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var user = await users.FindByIdAsync(_currentUser.Id.ToString());
            Assert.That((await roles.CreateAsync(new AppRole { Name = "Reader" })).Succeeded, Is.True);
            Assert.That((await users.AddToRoleAsync(user, "Reader")).Succeeded, Is.True);
            Assert.That((await users.AddClaimAsync(user, new Claim(ClaimTypes.Role, "ClaimOnly"))).Succeeded, Is.True);
            user.AvatarImage = [1, 2];
            Assert.That((await users.UpdateAsync(user)).Succeeded, Is.True);

            const string url = "/user/getCurrentUser";
            using (var sql = new SqlCapture(db.Database.GetDbConnection().Database))
            {
                var response = await client.GetFromJsonAsync<System.Text.Json.JsonElement>(url);
                var profile = response.GetProperty("result");
                Assert.That(profile.GetProperty("roles").EnumerateArray().Select(r => r.GetString()),
                    Is.EqualTo(new[] { "Reader" }));
                Assert.That(profile.GetProperty("avatarImage").GetBytesFromBase64(), Is.EqualTo(new byte[] { 1, 2 }));
                Assert.That(profile.GetProperty("hasPassword").GetBoolean(), Is.True);
                Assert.Multiple(() =>
                {
                    Assert.That(sql.Commands.Count(c => c.Contains("FROM users ")), Is.EqualTo(1));
                    Assert.That(sql.Commands.Count(c => c.Contains("FROM user_roles ")), Is.EqualTo(1));
                    Assert.That(sql.Commands.Count(c => c.Contains("FROM user_claims ")), Is.EqualTo(1));
                });
            }

            Assert.That((await users.RemoveFromRoleAsync(user, "Reader")).Succeeded, Is.True);
            var refreshed = await client.GetFromJsonAsync<System.Text.Json.JsonElement>(url);
            Assert.That(refreshed.GetProperty("result").GetProperty("roles").GetArrayLength(), Is.Zero);
            Assert.That((await users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddMinutes(5))).Succeeded, Is.True);
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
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
                await client.PostAsJsonAsync("/user/authentication", new
                {
                    email = "missing@example.com",
                    password = "wrong"
                });
            Assert.That((await client.PostAsJsonAsync("/user/authentication", new
            {
                email = "missing@example.com",
                password = "wrong"
            })).StatusCode,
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
    [Test]
    public async Task ReaderHttpWorkflowRequiresAuthenticationAndPersistsProgress()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<BookActivity.Infrastructure.Data.EF.BookActivityContext>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            string path = $"/api/reader/{active.Id}";
            Assert.That((await client.GetAsync(path + "/position")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            await Login(client);
            using var form = new MultipartFormDataContent();
            var pdf = new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
            for (var i = 0; i < 100; i++)
                pdf.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
            form.Add(new ByteArrayContent(pdf.Build()), "file", "book.pdf");
            var uploaded = await client.PostAsync(path + "/file", form);
            Assert.That(uploaded.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var state = await client.GetFromJsonAsync<System.Text.Json.JsonElement>(path + "/position");
            var fileVersion = state.GetProperty("version").GetGuid();
            var positionVersion = state.GetProperty("positionVersion").GetGuid();
            var saved = await client.PutAsJsonAsync(path + "/position", new
            {
                fileVersion,
                positionVersion,
                position = "page:25",
                fraction = 0.25,
                page = 25
            });
            Assert.That(saved.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            db.ChangeTracker.Clear();
            Assert.That((await db.ActiveBooks.FindAsync(active.Id)).ReadingFraction, Is.EqualTo(.25).Within(.0001));
            Assert.That((await client.GetAsync(path + "/file?version=" + fileVersion)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var note = await client.PostAsJsonAsync(path + "/notes", new
            {
                text = "Private thought",
                fileVersion,
                position = "page:25"
            });
            Assert.That(note.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var created = await note.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            var noteId = created.GetProperty("id").GetGuid();
            var noteVersion = created.GetProperty("version").GetGuid();
            var edit = new
            {
                text = "Edited private thought",
                fileVersion,
                position = "page:25",
                version = noteVersion
            };
            Assert.That((await client.PutAsJsonAsync(path + "/notes/" + noteId, edit)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That((await client.PutAsJsonAsync(path + "/notes/" + noteId, edit)).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(await client.GetStringAsync(path + "/notes"), Does.Contain("Edited private thought"));
            Assert.That((await client.DeleteAsync(path + "/file")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That((await client.DeleteAsync(path + "/file?version=" + Guid.NewGuid())).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That((await client.GetAsync(path + "/file?version=" + fileVersion)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await client.DeleteAsync(path + "/file?version=" + fileVersion)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That((await client.GetAsync(path + "/file")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(await client.GetStringAsync(path + "/notes"), Does.Contain("Edited private thought"));
            Assert.That((await client.DeleteAsync(path + "/notes/" + noteId)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That((await client.DeleteAsync(path + "/notes/" + noteId + "?version=" + noteVersion)).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            var list = await client.GetFromJsonAsync<System.Text.Json.JsonElement>(path + "/notes");
            Assert.That(list.GetArrayLength(), Is.EqualTo(1));
            var latestNoteVersion = list[0].GetProperty("version").GetGuid();
            Assert.That((await client.DeleteAsync(path + "/notes/" + noteId + "?version=" + latestNoteVersion)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That((await client.GetFromJsonAsync<System.Text.Json.JsonElement>(path + "/notes")).GetArrayLength(), Is.Zero);
        });
    }

    [Test]
    public async Task Fb2PreservesSourceAndTextPosition()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<BookActivity.Infrastructure.Data.EF.BookActivityContext>();
            var book = await DbDataCreator.CreateBookAsync(db);
            await Login(client);
            var bytes = "<FictionBook><body><section><p>Текст</p></section></body></FictionBook>"u8.ToArray();
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(book.Id.ToString()), "bookId");
            form.Add(new ByteArrayContent(bytes), "file", "book.fb2");
            var created = await client.PostAsync("/api/reader", form);
            created.EnsureSuccessStatusCode();
            var json = await created.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            var path = "/api/reader/" + json.GetProperty("activeBookId").GetGuid();
            var state = await client.GetFromJsonAsync<System.Text.Json.JsonElement>(path + "/position");
            Assert.That(state.GetProperty("fileName").GetString(), Is.EqualTo("book.fb2"));
            var fileVersion = state.GetProperty("version").GetGuid();
            Assert.That(await client.GetByteArrayAsync(path + "/file?version=" + fileVersion), Is.EqualTo(bytes));
            const string position = "epubcfi(/6/2!/4/2/1:2)";
            var saved = await client.PutAsJsonAsync(path + "/position", new
            {
                fileVersion,
                positionVersion = state.GetProperty("positionVersion").GetGuid(),
                position,
                fraction = 0.4
            });
            saved.EnsureSuccessStatusCode();
            var restored = await client.GetFromJsonAsync<System.Text.Json.JsonElement>(path + "/position");
            Assert.That(restored.GetProperty("position").GetString(), Is.EqualTo(position));
            Assert.That(await db.ActiveBooks.Select(b => b.ReadingFraction).SingleAsync(), Is.EqualTo(0.4));
        });
    }

    [Test]
    public async Task AddingBookRequiresFileAndCommitsItWithTheBook()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<BookActivity.Infrastructure.Data.EF.BookActivityContext>();
            var book = await DbDataCreator.CreateBookAsync(db);
            await Login(client);
            using var invalid = new MultipartFormDataContent();
            invalid.Add(new StringContent(book.Id.ToString()), "bookId");
            invalid.Add(new ByteArrayContent(new byte[] { 1 }), "file", "bad.pdf");
            Assert.That((await client.PostAsync("/api/reader", invalid)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            db.ChangeTracker.Clear();
            Assert.That(await db.ActiveBooks.CountAsync(), Is.Zero);
            var builder = new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
            builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
            using var valid = new MultipartFormDataContent();
            valid.Add(new StringContent(book.Id.ToString()), "bookId");
            valid.Add(new ByteArrayContent(builder.Build()), "file", "book.pdf");
            var response = await client.PostAsync("/api/reader", valid);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var json = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            var id = json.GetProperty("activeBookId").GetGuid();
            db.ChangeTracker.Clear();
            Assert.That(await db.ReaderFiles.AnyAsync(f => f.ActiveBookId == id), Is.True);
        });
    }
}
