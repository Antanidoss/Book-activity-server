using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookActivity.Application.Models.Dto.Create;
using BookActivity.Common.Test;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    [TestCase(true), TestCase(false), Category("CatalogFeedAudit")]
    public async Task CreatingBookRejectsTextBeyondCatalogLimit(bool checkTitle)
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            await LoginCatalogAdminAsync(client, scope.ServiceProvider);
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var author = await DbDataCreator.CreateAuthorAsync(db);
            var category = await DbDataCreator.CreateCategoryAsync(db);

            async Task<HttpResponseMessage> Create(bool exceedLimit)
            {
                var length = (checkTitle ? Book.MaxTitleLength : Book.MaxDescriptionLength) + (exceedLimit ? 1 : 0);
                var text = new string('a', length);
                var title = checkTitle ? text : $"Description length {length}";
                using var form = new MultipartFormDataContent
                {
                    { new StringContent(title), "title" },
                    { new StringContent(checkTitle ? "Description" : text), "description" },
                    { new ByteArrayContent(DbConstants.ImageData), "image", "cover.jpg" },
                    { new StringContent(author.Id.ToString()), "authorIds[0]" },
                    { new StringContent(category.Id.ToString()), "categoryIds[0]" }
                };
                return await client.PostAsync("/book/add", form);
            }

            using var valid = await Create(false);
            Assert.That(valid.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var count = await db.Books.CountAsync();
            using var invalid = await Create(true);
            Assert.That(await db.Books.CountAsync(), Is.EqualTo(count));
            Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var error = await invalid.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(error.GetProperty("errorCode").GetInt32(), Is.EqualTo(checkTitle ? 4026 : 4027));
        });
    }

    [Test, Category("CatalogFeedAudit")]
    public async Task PublishingQuoteFromReplacedFileReturnsLocationErrorCode()
    {
        await WithApi(async (client, services) =>
        {
            await Login(client);
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id);
            var file = new ReaderFile
            {
                ActiveBook = active,
                ActiveBookId = active.Id,
                Version = Guid.NewGuid(),
                PositionVersion = Guid.NewGuid(),
                FileName = "book.pdf",
                Content = [1]
            };
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();
            var quote = new CreateBookNoteDto
            {
                ActiveBookId = active.Id,
                Note = "Selected text",
                IsQuote = true,
                QuoteFileVersion = file.Version,
                QuoteLocation = "pdf:1:0:4"
            };
            using var valid = await client.PostAsJsonAsync("/bookNote/add", quote);
            Assert.That(valid.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            file.Version = Guid.NewGuid();
            await db.SaveChangesAsync();
            quote.Note = "Another selection from the old file";
            using var stale = await client.PostAsJsonAsync("/bookNote/add", quote);
            Assert.That(stale.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await db.BookNotes.CountAsync(n => n.ActiveBookId == active.Id), Is.EqualTo(1));
            Assert.That(stale.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/json"));
            var error = await stale.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(error.GetProperty("errorCode").GetInt32(), Is.EqualTo(4005));
        });
    }
}
