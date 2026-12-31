using BookActivity.Common.Test;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    [TestCase("book.pdf", 100, 65)]
    [TestCase("book.epub", null, 0)]
    [TestCase(null, 200, 130)]
    [TestCase(null, null, 0)]
    public async Task CompletesExistingReadingOnceAndPreservesPosition(string fileName, int? pages, int remaining)
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id)
            {
                ReadingFraction = .35,
                PaperPageCount = fileName == null ? pages : null,
                TimeOfUpdate = fileName == null ? default : DateTime.UtcNow
            };
            db.ActiveBooks.Add(active);
            var position = pages == null ? "epubcfi(/6/2)" : "page:35";
            if (fileName != null)
            {
                db.ReaderFiles.Add(new ReaderFile
                {
                    ActiveBook = active,
                    FileName = fileName,
                    PageCount = pages,
                    Position = position,
                    Version = Guid.NewGuid(),
                    PositionVersion = Guid.NewGuid(),
                    Content = [1]
                });
            }

            await db.SaveChangesAsync();
            var url = $"/api/reader/{active.Id}/complete";
            var anonymous = await client.PutAsJsonAsync(url, DateTime.UtcNow);
            Assert.That(anonymous.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            await Login(client);

            using var shelf = await client.PostAsJsonAsync("/graphql", new
            {
                query = """
                    { libraryPage(skip: 0, take: 1, sort: UPDATED_DESC, withFullRead: false) {
                        items { timeOfUpdate }
                    } }
                    """
            });
            var response = await shelf.Content.ReadFromJsonAsync<JsonElement>();
            var version = response.GetProperty("data").GetProperty("libraryPage")
                .GetProperty("items")[0].GetProperty("timeOfUpdate").GetString();
            Assert.That((await client.PutAsJsonAsync(url, version)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That((await client.PutAsJsonAsync(url, version)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(await db.ActiveBooks.Select(b => b.ReadingFraction).SingleAsync(), Is.EqualTo(1));
            Assert.That(await db.BookReadings.Select(r => r.FinishedAt).SingleAsync(), Is.Not.Null);
            var progress = await db.ReadingEvents.SingleAsync();
            Assert.That(progress.ProgressDelta, Is.EqualTo(.65).Within(.00001));
            Assert.That(progress.Pages, Is.EqualTo(remaining));
            if (fileName != null)
            {
                Assert.That(await db.ReaderFiles.Select(f => f.Position).SingleAsync(), Is.EqualTo(position));
            }

            var restart = await client.PostAsJsonAsync($"/api/diary/{active.Id}/reread", 1);
            Assert.That(restart.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            var stale = await client.PutAsJsonAsync(url, version);
            Assert.That(stale.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            var error = await stale.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(error.GetProperty("errorCode").GetInt32(),
                Is.EqualTo((int)ApiErrorCode.ReadingProgressConflict));
            Assert.That(await db.ActiveBooks.Select(b => b.ReadingFraction).SingleAsync(), Is.Zero);
        });
    }
}
