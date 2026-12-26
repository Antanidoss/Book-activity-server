using System.Net;
using System.Net.Http.Json;
using BookActivity.Common.Test;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    [Test]
    public async Task BookCoverUrlsArePublicVersionedAndDoNotLoadImagesInLists()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var directory = Path.Combine(AppContext.BaseDirectory, "PostImages");
            var jpeg = await File.ReadAllBytesAsync(Path.Combine(directory, "grayscale.jpg"));
            var book = await DbDataCreator.CreateBookAsync(db, imageData: jpeg);
            var active = new ActiveBook(book.Id, _currentUser.Id);
            db.ActiveBooks.Add(active);
            db.BookNotes.Add(new BookNote("Quote", active.Id) { IsQuote = true });
            db.BookOpinions.Add(new BookOpinion(5, "Review", _currentUser.Id, book.Id));
            db.BookShelves.Add(new BookShelf
            {
                UserId = _currentUser.Id,
                IsPublic = true,
                Name = "Shelf",
                Items = { new BookShelfItem { BookId = book.Id } }
            });
            await db.SaveChangesAsync();

            async Task<string[]> Covers(string field, string bookField)
            {
                var query = $$"""
                    {
                      books(take: 1) { items { cover: {{field}} } }
                      bookById(bookId: "{{book.Id}}") { cover: {{field}} }
                      bookDetails(bookId: "{{book.Id}}") { cover: {{field}} }
                      libraryPicks { items { cover: {{field}} } }
                      profileShelves(userId: "{{_currentUser.Id}}") { shelves { books { cover: {{field}} } } }
                      quotes(take: 1) { items { cover: {{bookField}} } }
                      profileReviews(userId: "{{_currentUser.Id}}") { items { cover: {{bookField}} } }
                    }
                    """;
                using var result = await client.PostAsJsonAsync("/graphql", new
                {
                    query
                });
                var json = JObject.Parse(await result.Content.ReadAsStringAsync());
                Assert.That(json["errors"], Is.Null, json.ToString());
                var covers = json.SelectTokens("$.data..cover").Values<string>().ToArray();
                Assert.That(covers, Has.Length.EqualTo(7));

                return covers;
            }

            const string field = "coverUrl";
            const string bookField = "bookCoverUrl";
            var path = $"/api/books/{book.Id}/cover";
            string url;
            using (var sql = new SqlCapture(db.Database.GetDbConnection().Database))
            {
                var urls = await Covers(field, bookField);
                url = urls[0];
                Assert.That(url, Does.StartWith($"{path}?v="));
                Assert.That(urls, Is.All.EqualTo(url));
                Assert.That(sql.Commands, Is.Not.Empty);
                Assert.That(string.Join('\n', sql.Commands), Does.Not.Contain("ImageData"));
            }

            var legacy = await Covers("imageDataBase64", "bookImageDataBase64");
            Assert.That(legacy, Is.All.EqualTo(Convert.ToBase64String(jpeg)));

            using var first = await client.GetAsync(url);
            Assert.That(await first.Content.ReadAsByteArrayAsync(), Is.EqualTo(jpeg));
            Assert.That(first.Content.Headers.ContentType.MediaType, Is.EqualTo("image/jpeg"));
            Assert.That(first.Headers.GetValues("X-Content-Type-Options"), Does.Contain("nosniff"));
            Assert.That(first.Headers.CacheControl.Public, Is.True);
            Assert.That(first.Headers.CacheControl.MaxAge, Is.EqualTo(TimeSpan.FromDays(365)));
            Assert.That(first.Headers.CacheControl.Extensions.Any(e => e.Name == "immutable"), Is.True);
            Assert.That(first.Headers.ETag, Is.Not.Null);
            await Login(client);
            using (var sql = new SqlCapture(db.Database.GetDbConnection().Database))
            {
                using var signedIn = await client.GetAsync(url);
                Assert.That(signedIn.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(sql.Commands, Has.Count.EqualTo(1), string.Join('\n', sql.Commands));
            }

            client.DefaultRequestHeaders.IfNoneMatch.Add(first.Headers.ETag);
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.NotModified));

            book.ImageData = await File.ReadAllBytesAsync(Path.Combine(directory, "6000x4200.png"));
            await db.SaveChangesAsync();
            var updated = await Covers(field, bookField);
            Assert.That(updated, Is.All.EqualTo(updated[0]));
            Assert.That(updated[0], Is.Not.EqualTo(url));
            using var next = await client.GetAsync(updated[0]);
            Assert.That(next.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(next.Content.Headers.ContentType.MediaType, Is.EqualTo("image/png"));
            Assert.That(next.Headers.ETag, Is.Not.EqualTo(first.Headers.ETag));

            foreach (var unversioned in new[] { url, path, $"{path}?v=invalid" })
            {
                using var response = await client.GetAsync(unversioned);
                Assert.That(response.Headers.CacheControl.NoCache, Is.True);
            }

            book.ImageData = "<svg onload='alert(1)'/>"u8.ToArray();
            await db.SaveChangesAsync();
            Assert.That((await client.GetAsync(path)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That((await client.GetAsync($"/api/books/{Guid.NewGuid()}/cover")).StatusCode,
                Is.EqualTo(HttpStatusCode.NotFound));
        });
    }
}
