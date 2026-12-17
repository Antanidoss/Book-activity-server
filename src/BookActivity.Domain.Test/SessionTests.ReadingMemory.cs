using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookActivity.Common.Test;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    [Test]
    public async Task ReadingMemoryIsPrivateAndDraftRequiresSameAccount()
    {
        await WithApi(async (client, services) =>
        {
            const string route = "/api/feed/memory";
            using var guest = await client.GetAsync(route);
            Assert.That(guest.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            await Login(client);
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id);
            db.ActiveBooks.Add(active);
            db.BookNotes.Add(new BookNote("Private", active.Id) { TimeOfCreation = DateTime.UtcNow.AddYears(-1) });
            await db.SaveChangesAsync();

            using var response = await client.GetAsync(route);
            var memory = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(response.Headers.CacheControl?.NoStore, Is.True);
            Assert.That(memory.GetProperty("userId").GetGuid(), Is.EqualTo(_currentUser.Id));
            Assert.That(memory.GetProperty("text").GetString(), Is.EqualTo("Private"));

            async Task<HttpResponseMessage> Publish(Guid expectedUserId)
            {
                using var form = new MultipartFormDataContent();
                form.Add(new StringContent("Book"), "title");
                form.Add(new StringContent("""[{"text":"Edited"}]"""), "content");
                form.Add(new StringContent(expectedUserId.ToString()), "expectedUserId");

                return await client.PostAsync("/api/feed/posts", form);
            }

            using var rejected = await Publish(Guid.NewGuid());
            Assert.That(rejected.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var error = await rejected.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(error.GetProperty("errorCode").GetInt32(), Is.EqualTo(4031));
            Assert.That(await db.Posts.AnyAsync(), Is.False);

            using var created = await Publish(_currentUser.Id);
            Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That((await db.BookNotes.AsNoTracking().SingleAsync()).Note, Is.EqualTo("Private"));
        });
    }
}
