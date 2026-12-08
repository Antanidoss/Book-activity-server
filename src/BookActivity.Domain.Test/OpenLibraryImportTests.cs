using System.Text.Json;
using BookActivity.Common.Test;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Initialization;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Test;

public class OpenLibraryImportTests : BaseTest
{
    [Test]
    public async Task MissingWorkIsNotPermanentlySkipped()
    {
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            await new OpenLibraryCatalogImporter().ImportAsync(db,
                new[] { new OpenLibraryEdition("/works/OL1W", "/books/OL1M", "Книга") },
                new Dictionary<string, JsonElement>(), new Dictionary<string, JsonElement>(),
                new byte[] { 1 }, CancellationToken.None);
            var skipped = await db.OpenLibrarySkippedWorks.SingleAsync();
            Assert.That(skipped.RetryAfter, Is.GreaterThan(DateTime.UtcNow));
        });
    }

    [Test]
    public async Task ImportsAllAuthorsAndReusesTheirSourceIdentifiers()
    {
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            var editions = new[] { new OpenLibraryEdition("/works/OL1W", "/books/OL1M", "Первая"),
                new OpenLibraryEdition("/works/OL2W", "/books/OL2M", "Вторая") };
            using var work = JsonDocument.Parse("""{"authors":[{"author":{"key":"/authors/OL1A"}},{"author":{"key":"/authors/OL2A"}}]}""");
            using var first = JsonDocument.Parse("""{"name":"Иван Иванов"}""");
            using var second = JsonDocument.Parse("""{"name":"Пётр Петров"}""");
            var works = editions.ToDictionary(x => x.WorkKey, _ => work.RootElement);
            var authors = new Dictionary<string, JsonElement>
            {
                ["/authors/OL1A"] = first.RootElement,
                ["/authors/OL2A"] = second.RootElement
            };
            var count = await new OpenLibraryCatalogImporter().ImportAsync(db, editions, works, authors,
                new byte[] { 1 }, CancellationToken.None);
            Assert.That(count, Is.EqualTo(2));
            Assert.That(await db.Authors.CountAsync(), Is.EqualTo(2));
            var books = await db.Books.Include(b => b.BookAuthors).ToListAsync();
            Assert.That(books.All(b => b.BookAuthors.Count() == 2), Is.True);
        });
    }

    [Test]
    public async Task RecordsIncompleteCandidatesAndContinuesToNextBook()
    {
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            var editions = new[] { new OpenLibraryEdition("/works/OL1W", "/books/OL1M", "Без автора"),
                new OpenLibraryEdition("/works/OL2W", "/books/OL2M", "С автором") };
            using var incomplete = JsonDocument.Parse("{}");
            using var work = JsonDocument.Parse("""{"authors":[{"author":{"key":"/authors/OL1A"}}]}""");
            using var author = JsonDocument.Parse("""{"name":"Иван Иванов"}""");
            var works = new Dictionary<string, JsonElement>
            {
                [editions[0].WorkKey] = incomplete.RootElement,
                [editions[1].WorkKey] = work.RootElement
            };
            var authors = new Dictionary<string, JsonElement> { ["/authors/OL1A"] = author.RootElement };
            var count = await new OpenLibraryCatalogImporter().ImportAsync(db, editions, works, authors,
                new byte[] { 1 }, CancellationToken.None, 1);
            Assert.That(count, Is.EqualTo(1));
            Assert.That(await db.OpenLibrarySkippedWorks.Select(x => x.WorkKey).SingleAsync(), Is.EqualTo("/works/OL1W"));
            Assert.That((await db.Books.SingleAsync()).Title, Is.EqualTo("С автором"));
        });
    }

    [Test]
    public async Task ImportsOnceAndPreservesAdministratorChanges()
    {
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            var edition = new OpenLibraryEdition("/works/OL1W", "/books/OL1M", "Русская книга");
            using var work = JsonDocument.Parse("""{"description":"Первое описание","authors":[{"author":{"key":"/authors/OL1A"}}]}""");
            using var author = JsonDocument.Parse("""{"name":"Иван Иванов"}""");
            var works = new Dictionary<string, JsonElement> { [edition.WorkKey] = work.RootElement };
            var authors = new Dictionary<string, JsonElement> { ["/authors/OL1A"] = author.RootElement };
            var importer = new OpenLibraryCatalogImporter();
            Assert.That(await importer.ImportAsync(db, new[] { edition }, works, authors, new byte[] { 1 }, CancellationToken.None), Is.EqualTo(1));
            var book = await db.Books.SingleAsync();
            book.Description = "Правка администратора";
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var updatedEdition = edition with
            {
                Title = "Обновлённое название",
                CoverId = 123
            };
            Assert.That(await importer.ImportAsync(db, new[] { updatedEdition }, works, authors, new byte[] { 1 }, CancellationToken.None), Is.Zero);
            Assert.That(await db.Books.CountAsync(), Is.EqualTo(1));
            Assert.That((await db.Books.SingleAsync()).Description, Is.EqualTo("Правка администратора"));
            Assert.That((await db.Books.SingleAsync()).Title, Is.EqualTo("Обновлённое название"));
            Assert.That((await db.Books.SingleAsync()).OpenLibraryCoverId, Is.EqualTo(123));
            book = await db.Books.SingleAsync();
            book.CoverEditedByAdmin = true;
            book.OpenLibraryCoverId = null;
            book.TitleEditedByAdmin = true;
            book.DescriptionEditedByAdmin = true;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            await importer.ImportAsync(db, new[] { updatedEdition with { Title = "Новое название", CoverId = 456 } }, works, authors,
                new byte[] { 1 }, CancellationToken.None);
            Assert.That((await db.Books.SingleAsync()).OpenLibraryCoverId, Is.Null);
            Assert.That((await db.Books.SingleAsync()).Title, Is.EqualTo("Обновлённое название"));
        });
    }
}
