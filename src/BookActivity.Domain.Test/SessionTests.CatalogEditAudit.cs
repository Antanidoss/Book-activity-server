using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookActivity.Common.Test;
using BookActivity.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    [TestCase(true), TestCase(false), Category("FeedTranslationAudit")]
    public async Task CatalogEditReportsASelectionDeletedWhileTheFormWasOpen(bool deleteAuthor)
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            await LoginCatalogAdminAsync(client, scope.ServiceProvider);
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var author = await DbDataCreator.CreateAuthorAsync(db, "Another", "Writer");
            var category = await DbDataCreator.CreateCategoryAsync(db, "New category");
            if (deleteAuthor)
                db.Authors.Remove(author);
            else
                db.Categories.Remove(category);
            await db.SaveChangesAsync();

            using var response = await client.PutAsJsonAsync("/book/update", new
            {
                bookId = book.Id,
                title = "Edited title",
                authorIds = new[] { author.Id },
                categoryIds = new[] { category.Id }
            });
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var title = await db.Books.Where(b => b.Id == book.Id).Select(b => b.Title).SingleAsync();
            Assert.That(title, Is.EqualTo(book.Title));
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/json"));
            var error = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(error.GetProperty("errorCode").GetInt32(), Is.EqualTo(4019));
        });
    }
}
