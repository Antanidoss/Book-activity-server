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
    [Test]
    public async Task ReadingTimerSerializesConcurrentStartsAndSavesOnePaperFinish()
    {
        const string url = "/api/reader/timer";
        await WithApi(async (client, services) =>
        {
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            await Login(client);
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { PaperPageCount = 50 };
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();

            var start = $"{url}/start/{active.Id}";
            var expected = new[] { HttpStatusCode.OK, HttpStatusCode.Conflict };
            var starts = await Task.WhenAll(client.PostAsync(start, null), client.PostAsync(start, null));
            Assert.That(starts.Select(r => r.StatusCode), Is.EquivalentTo(expected));
            var current = await client.GetFromJsonAsync<JsonElement>(url);
            var id = current.GetProperty("id").GetGuid();
            var version = current.GetProperty("version").GetInt32();
            var updated = Uri.EscapeDataString(current.GetProperty("bookUpdatedAt").GetString()!);
            var finish = $"{url}/{id}/finish?version={version}&currentPage=50&expectedUpdate={updated}";
            var results = await Task.WhenAll(client.PostAsync(finish, null), client.PostAsync(finish, null));
            Assert.That(results.Select(r => r.StatusCode), Is.EquivalentTo(expected));
            var conflict = results.Single(r => r.StatusCode == HttpStatusCode.Conflict);
            var error = await conflict.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(error.GetProperty("errorCode").GetInt32(), Is.EqualTo((int)ApiErrorCode.PaperBookConflict));
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(await db.ReadingEvents.CountAsync(), Is.EqualTo(1));
            Assert.That(await db.ReadingSessions.Select(s => s.EndProgress).SingleAsync(), Is.EqualTo(1));
        });
    }
}
