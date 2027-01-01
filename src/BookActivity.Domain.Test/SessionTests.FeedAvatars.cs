using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookActivity.Common.Test;
using BookActivity.Domain.Commands.Feed;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    [Test]
    public async Task ReviewServesABoundedThumbnailForALargeLegacyAvatar()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            using var image = new SKBitmap(512, 512, SKColorType.Rgba8888, SKAlphaType.Opaque);
            new Random(42).NextBytes(image.GetPixelSpan());
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            Assert.That(png.Size, Is.GreaterThan(300 * 1024));
            var author = new AppUser("Reader", png.ToArray(), "reader@example.org");
            db.Users.Add(author);
            var book = await DbDataCreator.CreateBookAsync(db);
            db.BookOpinions.Add(new BookOpinion(5, "Review", author.Id, book.Id));
            await db.SaveChangesAsync();

            var feed = await client.GetFromJsonAsync<JsonElement>("/api/feed/guest?avatarUrls=true");
            var url = feed[0].GetProperty("avatarUrl").GetString();
            var thumbnail = await client.GetByteArrayAsync(url);
            Assert.That(thumbnail.Length, Is.LessThanOrEqualTo(300 * 1024));
            Assert.That(SKBitmap.DecodeBounds(thumbnail).Size, Is.EqualTo(new SKSizeI(256, 256)));
        });
    }

    [Test]
    public async Task FeedProjectsOnlyAvatarVersionsAndBoundsLegacyUploads()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var user = await db.Users.SingleAsync(u => u.Id == _currentUser.Id);
            user.AvatarImage = new byte[5 * 1024 * 1024 + 1];
            var post = new Post { UserId = user.Id, Content = "[]" };
            db.Posts.Add(post);
            await db.SaveChangesAsync();

            using var sql = new SqlCapture(db.Database.GetDbConnection().Database);
            using var scope = services.CreateScope();
            var item = await scope.ServiceProvider.GetRequiredService<ISender>()
                .Send(new GetPost(post.Id, AvatarUrls: true));
            Assert.That(item.AvatarUrl, Is.Null);
            Assert.That(item.AvatarDataBase64, Is.Null);
            Assert.That(sql.Commands.Single(c => c.Contains("AvatarImage")), Does.Contain("sha256("));
        });
    }

    [Test]
    public async Task FeedAvatarUrlsReplaceInlineImagesAndRevalidateAfterChanges()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var directory = Path.Combine(AppContext.BaseDirectory, "PostImages");
            var jpeg = await File.ReadAllBytesAsync(Path.Combine(directory, "progressive.jpg"));
            var author = new AppUser("Writer", jpeg, "writer@example.org");
            db.Users.Add(author);
            var post = new Post { UserId = author.Id, Content = "[]" };
            db.Posts.Add(post);
            await db.SaveChangesAsync();

            var path = $"/api/feed/post/{post.Id}";
            var legacy = await client.GetFromJsonAsync<JsonElement>(path);
            Assert.That(legacy.GetProperty("avatarDataBase64").GetBytesFromBase64(), Is.EqualTo(jpeg));

            string Avatar(JsonElement item)
            {
                Assert.That(item.TryGetProperty("avatarDataBase64", out _), Is.False);
                return item.GetProperty("avatarUrl").GetString();
            }

            var guest = await client.GetByteArrayAsync("/api/feed/guest?avatarUrls=true");
            Assert.That(guest.Length, Is.LessThan(2048));
            var url = Avatar(JsonSerializer.Deserialize<JsonElement>(guest)[0]);
            Assert.That(url, Does.StartWith($"/api/feed/avatars/{author.Id}?v="));
            var posts = await client.GetFromJsonAsync<JsonElement>($"/api/feed/posts/{author.Id}?avatarUrls=true");
            Assert.That(Avatar(posts[0]), Is.EqualTo(url));
            Assert.That(Avatar(await client.GetFromJsonAsync<JsonElement>(path + "?avatarUrls=true")), Is.EqualTo(url));

            using var first = await client.GetAsync(url);
            Assert.That(await first.Content.ReadAsByteArrayAsync(), Is.EqualTo(jpeg));
            Assert.That(first.Content.Headers.ContentType.MediaType, Is.EqualTo("image/jpeg"));
            Assert.That(first.Headers.GetValues("X-Content-Type-Options"), Does.Contain("nosniff"));
            Assert.That(first.Headers.CacheControl.Private, Is.True);
            Assert.That(first.Headers.CacheControl.NoCache, Is.True);
            client.DefaultRequestHeaders.IfNoneMatch.Add(first.Headers.ETag);
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.NotModified));

            author.AvatarImage = await File.ReadAllBytesAsync(Path.Combine(directory, "grayscale.jpg"));
            await db.SaveChangesAsync();
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            var changed = Avatar(await client.GetFromJsonAsync<JsonElement>(path + "?avatarUrls=true"));
            Assert.That(changed, Is.Not.EqualTo(url));
            Assert.That(await client.GetByteArrayAsync(changed), Is.EqualTo(author.AvatarImage));

            await Login(client);
            using var feed = await client.PostAsJsonAsync("/api/feed/list?avatarUrls=true",
                new
                {
                    sessionId = Guid.NewGuid()
                });
            feed.EnsureSuccessStatusCode();
            var page = await feed.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(Avatar(page.GetProperty("items")[0]), Is.EqualTo(changed));

            author.AvatarImage = "<svg/>"u8.ToArray();
            await db.SaveChangesAsync();
            var invalid = Avatar(await client.GetFromJsonAsync<JsonElement>(path + "?avatarUrls=true"));
            Assert.That((await client.GetAsync(invalid)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            author.AvatarImage = null;
            await db.SaveChangesAsync();
            var missing = await client.GetFromJsonAsync<JsonElement>(path + "?avatarUrls=true");
            Assert.That(missing.TryGetProperty("avatarUrl", out _), Is.False);
            Assert.That(missing.TryGetProperty("avatarDataBase64", out _), Is.False);
            Assert.That((await client.GetAsync(changed)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
    }

    [Test]
    public async Task OnlyPublicContributionsGrantFeedAvatarAccess()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var jpeg = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "PostImages", "grayscale.jpg"));
            var author = new AppUser("Reader", jpeg, "reader@example.org");
            db.Users.Add(author);
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, author.Id);
            var note = new BookNote("Private", active.Id);
            var post = new Post { UserId = _currentUser.Id, Content = "[]" };
            var comment = new PostComment { PostId = post.Id, UserId = author.Id, Text = "Hello" };
            db.ActiveBooks.Add(active);
            db.BookNotes.Add(note);
            db.Posts.Add(post);
            db.PostComments.Add(comment);
            await db.SaveChangesAsync();

            var page = await client.GetFromJsonAsync<JsonElement>(
                $"/api/feed/posts/{post.Id}/comments?skip=0&avatarUrls=true");
            var item = page.GetProperty("items")[0];
            Assert.That(item.TryGetProperty("avatarDataBase64", out _), Is.False);
            var url = item.GetProperty("avatarUrl").GetString();
            using var response = await client.GetAsync(url);
            response.EnsureSuccessStatusCode();
            client.DefaultRequestHeaders.IfNoneMatch.Add(response.Headers.ETag);
            db.PostComments.Remove(comment);
            await db.SaveChangesAsync();
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            note.IsQuote = true;
            await db.SaveChangesAsync();
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.NotModified));
            note.IsQuote = false;
            var review = new BookOpinion(4, "", author.Id, book.Id);
            db.BookOpinions.Add(review);
            await db.SaveChangesAsync();
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            review.Description = "Review";
            await db.SaveChangesAsync();
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.NotModified));
        });
    }
}
