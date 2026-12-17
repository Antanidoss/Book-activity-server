using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookActivity.Common.Test;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Writer;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    private const string PaperEndpoint = "/api/reader/paper";
    private const string CompletedEndpoint = "/api/reader/completed";

    [TestCase("/api/reader")]
    [TestCase(PaperEndpoint)]
    [TestCase(CompletedEndpoint)]
    public async Task ReaderStartsAndRetriesAddOnlyOwnedShelvesAtomically(string endpoint)
    {
        await WithApi(async (client, services) =>
        {
            await Login(client);
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var other = new AppUser("OtherReader", "other@example.test");
            db.Users.Add(other);
            await db.SaveChangesAsync();

            BookShelf Shelf(string name, Guid owner) =>
                new()
                {
                    Name = name,
                    UserId = owner,
                    CreatedAt = DateTime.UtcNow
                };

            var original = Shelf("Original", _currentUser.Id);
            original.Items.Add(new BookShelfItem { BookId = book.Id });
            var first = Shelf("First", _currentUser.Id);
            var second = Shelf("Second", _currentUser.Id);
            var retry = Shelf("Retry", _currentUser.Id);
            var foreign = Shelf("Private", other.Id);
            db.BookShelves.AddRange(original, first, second, retry, foreign);

            var owner = db.Users.Where(u => u.Id == _currentUser.Id);
            var wanted = owner.SelectMany(u => u.WantedBooks).Where(b => b.Id == book.Id);
            var plans = db.LibraryPlans.Where(p => p.UserId == _currentUser.Id && p.BookId == book.Id);

            async Task PlanBook()
            {
                (await owner.SingleAsync()).WantedBooks.Add(await db.Books.SingleAsync(b => b.Id == book.Id));
                db.LibraryPlans.Add(new LibraryPlan
                {
                    UserId = _currentUser.Id,
                    BookId = book.Id,
                    AddedAt = DateTime.UtcNow
                });
                await db.SaveChangesAsync();
                db.ClearChangeTracker();
            }

            var builder = new PdfDocumentBuilder();
            builder.AddPage(PageSize.A4);
            var pdf = builder.Build();

            async Task<HttpResponseMessage> Start(params Guid[] ids)
            {
                var url = endpoint + "?" + string.Join("&", ids.Select(id => $"shelfIds={id}"));
                if (endpoint == PaperEndpoint)
                {
                    return await client.PostAsJsonAsync(url,
                        new
                        {
                            bookId = book.Id,
                            totalPages = 60,
                            currentPage = 5
                        });
                }

                if (endpoint == CompletedEndpoint)
                {
                    return await client.PostAsJsonAsync(url, book.Id);
                }

                using var form = new MultipartFormDataContent
                {
                    { new StringContent(book.Id.ToString()), "bookId" },
                    { new ByteArrayContent(pdf), "file", "book.pdf" }
                };

                return await client.PostAsync(url, form);
            }

            var items = db.BookShelfItems.Where(i => i.BookId == book.Id).Select(i => i.ShelfId);
            await PlanBook();
            using var denied = await Start(first.Id, foreign.Id);
            Assert.That(denied.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            var error = await denied.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(error.GetProperty("errorCode").GetInt32(), Is.EqualTo((int)ApiErrorCode.MissingShelf));
            Assert.That(await db.ActiveBooks.AnyAsync(), Is.False);
            Assert.That(await db.ReaderFiles.AnyAsync(), Is.False);
            Assert.That(await items.SingleAsync(), Is.EqualTo(original.Id));
            Assert.That(await wanted.AnyAsync(), Is.True);
            Assert.That(await plans.AnyAsync(), Is.True);

            using var added = await Start(second.Id, first.Id, first.Id);
            added.EnsureSuccessStatusCode();
            Assert.That(await items.ToArrayAsync(), Is.EquivalentTo(new[] { original.Id, first.Id, second.Id }));
            Assert.That(await wanted.AnyAsync(), Is.False);
            Assert.That(await plans.AnyAsync(), Is.False);

            await PlanBook();
            using var missing = await Start(retry.Id, Guid.NewGuid());
            Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(await items.CountAsync(), Is.EqualTo(3));

            using var repeated = await Start(first.Id, retry.Id);
            repeated.EnsureSuccessStatusCode();
            Assert.That(await db.ActiveBooks.CountAsync(), Is.EqualTo(1));
            Assert.That(await items.ToArrayAsync(),
                Is.EquivalentTo(new[] { original.Id, first.Id, second.Id, retry.Id }));
            Assert.That(await wanted.AnyAsync(), Is.False);
            Assert.That(await plans.AnyAsync(), Is.False);
        });
    }
}
