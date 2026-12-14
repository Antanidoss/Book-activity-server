using System.Net;
using BookActivity.Common.Test;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    [TestCase(false), TestCase(true), Category("FollowupAudit")]
    public async Task DeletingBookWithLikedQuoteReturnsHandledResponse(bool fromCatalog)
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            if (fromCatalog)
            {
                await LoginCatalogAdminAsync(client, scope.ServiceProvider);
            }
            else
            {
                await Login(client);
            }

            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id);
            var quote = new BookNote("A memorable line", active.Id) { IsQuote = true };
            var reader = new AppUser("Reader", "reader@example.com");
            db.ActiveBooks.Add(active);
            db.BookNotes.Add(quote);
            db.Users.Add(reader);
            db.BookNoteLikes.Add(new BookNoteLike(quote.Id, reader.Id));
            await db.SaveChangesAsync();

            var url = fromCatalog ? $"/book/remove?bookId={book.Id}" : $"/activeBook/remove?activeBookId={active.Id}";
            using var response = await client.DeleteAsync(url);
            if (!response.IsSuccessStatusCode)
            {
                await db.BookNoteLikes.Where(l => l.BookNoteId == quote.Id).ExecuteDeleteAsync();
                using var retry = await client.DeleteAsync(url);
                Assert.That(retry.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }

            Assert.That(response.StatusCode, Is.AnyOf(HttpStatusCode.OK, HttpStatusCode.BadRequest, HttpStatusCode.Conflict));
        });
    }

    [TestCase(true), TestCase(false), Category("FollowupAudit")]
    public async Task CreatingBookWithStaleCatalogSelectionReturnsClientError(bool missingAuthor)
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            await LoginCatalogAdminAsync(client, scope.ServiceProvider);
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var author = await DbDataCreator.CreateAuthorAsync(db);
            var category = await DbDataCreator.CreateCategoryAsync(db);

            async Task<HttpStatusCode> Create(string title, Guid authorId, Guid categoryId)
            {
                using var form = new MultipartFormDataContent
                {
                    { new StringContent(title), "title" },
                    { new StringContent("Description"), "description" },
                    { new ByteArrayContent(DbConstants.ImageData), "image", "cover.jpg" },
                    { new StringContent(authorId.ToString()), "authorIds[0]" },
                    { new StringContent(categoryId.ToString()), "categoryIds[0]" }
                };
                using var response = await client.PostAsync("/book/add", form);
                return response.StatusCode;
            }

            Assert.That(await Create("Valid selection", author.Id, category.Id), Is.EqualTo(HttpStatusCode.OK));
            var status = await Create("Stale selection", missingAuthor ? Guid.NewGuid() : author.Id,
                missingAuthor ? category.Id : Guid.NewGuid());
            Assert.That(await db.Books.AnyAsync(b => b.Title == "Stale selection"), Is.False);
            Assert.That(status, Is.EqualTo(HttpStatusCode.BadRequest));
        });
    }
}
