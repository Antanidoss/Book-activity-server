using System.Net.Http.Json;
using System.Text.Json;
using BookActivity.Common.Test;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    [Test]
    public async Task FeedLikesAreSpecificToTheItemTypeAndSignedInViewer()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var author = new AppUser("Writer", "writer@example.com");
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            Assert.That((await manager.CreateAsync(author)).Succeeded, Is.True);

            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, author.Id);
            var quote = new BookNote("Quote", active.Id) { IsQuote = true };
            var review = new BookOpinion(4, "Review", author.Id, book.Id);
            var post = new Post { Id = review.Id, UserId = author.Id, Content = "[]" };
            db.ActiveBooks.Add(active);
            db.BookNotes.Add(quote);
            db.BookOpinions.Add(review);
            db.Posts.AddRange(post, new Post { UserId = author.Id, Content = "[]" });
            db.PostLikes.Add(new PostLike { PostId = post.Id, UserId = _currentUser.Id });
            db.BookNoteLikes.Add(new BookNoteLike(quote.Id, author.Id));
            db.BookOpinionLikes.AddRange(
                new BookOpinionLike(book.Id, author.Id, author.Id),
                new BookOpinionLike(book.Id, author.Id, _currentUser.Id));
            await db.SaveChangesAsync();

            var details = $"/api/feed/post/{post.Id}";
            var profile = $"/api/feed/posts/{author.Id}";
            AssertLikes(await client.GetFromJsonAsync<JsonElement>(details), 1, false);
            var guestPosts = await client.GetFromJsonAsync<JsonElement[]>(profile);
            AssertLikes(guestPosts.Single(p => p.GetProperty("id").GetGuid() == post.Id), 1, false);

            await Login(client);
            AssertLikes(await client.GetFromJsonAsync<JsonElement>(details), 1, true);
            var posts = await client.GetFromJsonAsync<JsonElement[]>(profile);
            AssertLikes(posts.Single(p => p.GetProperty("id").GetGuid() == post.Id), 1, true);
            AssertLikes(posts.Single(p => p.GetProperty("id").GetGuid() != post.Id), 0, false);

            using var sql = new SqlCapture(db.Database.GetDbConnection().Database);
            using var response = await client.PostAsJsonAsync("/api/feed/list", new
            {
                sessionId = Guid.NewGuid()
            });
            response.EnsureSuccessStatusCode();
            Assert.That(sql.Commands.Count(command => command.Contains("_likes")), Is.EqualTo(1));

            var page = await response.Content.ReadFromJsonAsync<JsonElement>();
            var items = page.GetProperty("items").EnumerateArray();
            AssertLikes(items.Single(i => i.GetProperty("type").GetString() == "quote"), 1, false);
            AssertLikes(items.Single(i => i.GetProperty("type").GetString() == "review"), 2, true);
            AssertLikes(items.Single(i => i.GetProperty("type").GetString() == "post" &&
                i.GetProperty("id").GetGuid() == post.Id), 1, true);
        });

        static void AssertLikes(JsonElement item, int count, bool liked)
        {
            Assert.That(item.GetProperty("likesCount").GetInt32(), Is.EqualTo(count));
            Assert.That(item.GetProperty("hasLike").GetBoolean(), Is.EqualTo(liked));
        }
    }
}
