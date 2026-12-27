using System.Net;
using BookActivity.Common.Test;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    [Test]
    public async Task DownloadsOnlyTheRequestedBytesOfTheOwnersCurrentFile()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id);
            var file = new ReaderFile
            {
                ActiveBook = active,
                Version = Guid.NewGuid(),
                PositionVersion = Guid.NewGuid(),
                FileName = "book.pdf",
                Content = "%PDF-123456"u8.ToArray()
            };
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();

            var path = $"/api/reader/{active.Id}/file?version=";
            var url = path + file.Version;
            client.DefaultRequestHeaders.Range = new(3, 5);
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            await Login(client);
            using var capture = new SqlCapture(db.Database.GetDbConnection().Database);
            using var result = await client.GetAsync(url);
            Assert.That(result.StatusCode, Is.EqualTo(HttpStatusCode.PartialContent));
            Assert.That(await result.Content.ReadAsStringAsync(), Is.EqualTo("F-1"));
            Assert.That(result.Content.Headers.ContentRange.ToString(), Is.EqualTo("bytes 3-5/11"));
            Assert.That(result.Headers.GetValues("Access-Control-Expose-Headers"), Does.Contain("Content-Range"));
            Assert.That(result.Headers.CacheControl.NoStore, Is.True);
            Assert.That(result.Headers.CacheControl.Private, Is.True);
            Assert.That(capture.Commands.Any(sql =>
                sql.Contains("substring", StringComparison.OrdinalIgnoreCase)), Is.True);

            client.DefaultRequestHeaders.Range = new(9, 99);
            using var tail = await client.GetAsync(url);
            Assert.That(await tail.Content.ReadAsStringAsync(), Is.EqualTo("56"));
            Assert.That(tail.Content.Headers.ContentRange.ToString(), Is.EqualTo("bytes 9-10/11"));
            client.DefaultRequestHeaders.Range = new(11, null);
            using var invalid = await client.GetAsync(url);
            Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.RequestedRangeNotSatisfiable));
            Assert.That(invalid.Content.Headers.ContentRange.ToString(), Is.EqualTo("bytes */11"));
            Assert.That((await client.GetAsync(path + Guid.NewGuid())).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

            client.DefaultRequestHeaders.Range = null;
            using var whole = await client.GetAsync(url);
            Assert.That(whole.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await whole.Content.ReadAsByteArrayAsync(), Is.EqualTo(file.Content));

            var other = new AppUser("OtherReader", "other@example.test");
            db.Users.Add(other);
            await db.SaveChangesAsync();
            await db.ActiveBooks.Where(b => b.Id == active.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(b => b.UserId, other.Id));
            client.DefaultRequestHeaders.Range = new(0, 3);
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
    }
}
