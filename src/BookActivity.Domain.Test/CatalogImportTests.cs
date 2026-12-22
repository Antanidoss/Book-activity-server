using System.Text.Json;
using BookActivity.Common.Test;
using BookActivity.Domain.Commands.CategoryCommands.CreateCategory;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Initialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MediatR;

namespace BookActivity.Domain.Test;

public class CatalogImportTests : BaseTest
{
    private string _directory;
    private readonly Guid _authorId = Guid.NewGuid();
    private readonly Guid _categoryId = Guid.NewGuid();
    private readonly Guid _bookId = Guid.NewGuid();

    [SetUp]
    public void CreateCatalog()
    {
        _directory = Path.Combine(Path.GetTempPath(), "book-catalog-" + Guid.NewGuid());
        Directory.CreateDirectory(Path.Combine(_directory, "covers"));
        File.WriteAllBytes(Path.Combine(_directory, "covers", "cover.jpg"), [1, 2, 3]);
        Write("authors.json", new[] { new { id = _authorId, firstName = "Jack", surname = "London" } });
        Write("categories.json", new[] { new { id = _categoryId, title = "Fiction" } });
        Write("books.json", new[] { Book(_bookId, "The Sea-Wolf") });
    }

    [TearDown]
    public void RemoveCatalog() => Directory.Delete(_directory, true);

    private object Book(Guid id, string title, string cover = "cover.jpg", Guid? authorId = null) =>
        new
        {
            id,
            title,
            description = "Description",
            cover,
            authorIds = new[] { authorId ?? _authorId },
            categoryIds = new[] { _categoryId }
        };

    private void Write(string file, object data) => File.WriteAllText(Path.Combine(_directory, file), JsonSerializer.Serialize(data));

    [TestCase("Fiction")]
    [TestCase("  Fiction  ")]
    [Category("ReaderCatalogSearchAudit")]
    public async Task CatalogImportReportsCategoryIdCollision(string importedTitle)
    {
        await WithServicesAsync(async (services, db) =>
        {
            var context = (BookActivityContext)db;
            var sender = services.GetRequiredService<ISender>();
            Write("categories.json", new[] { new { id = _categoryId, title = importedTitle } });
            var existing = await sender.Send(new CreateCategoryCommand("fiction"));
            var match = await sender.Send(new CreateCategoryCommand("Fiction"));
            Assert.That(match.Id, Is.EqualTo(existing.Id));

            // The input catalog refers to "Fiction" using a different, stable ID.
            var diagnostic = string.Empty;
            try
            {
                await new CatalogImporter().ImportAsync(context, _directory);
            }
            catch (InvalidDataException error)
            {
                diagnostic = error.Message;
            }

            var categoryCount = await context.Categories.CountAsync();
            var bookCount = await context.Books.CountAsync();
            Assert.Multiple(() =>
            {
                Assert.That(categoryCount, Is.EqualTo(1));
                Assert.That(bookCount, Is.Zero);
                Assert.That(diagnostic, Does.Contain(existing.Id.ToString()).And.Contain(_categoryId.ToString()));
            });
        });
    }

    [Test]
    public async Task Import_IsAdditive_AndPreservesEditsAndSharedAuthors()
    {
        await WithServicesAsync(async (_, db) =>
        {
            var context = (BookActivityContext)db;
            var importer = new CatalogImporter();
            Assert.That(await importer.ImportAsync(context, _directory), Is.EqualTo(1));
            context.ClearChangeTracker();
            var book = await context.Books.Include(b => b.BookAuthors).Include(b => b.BookCategories).SingleAsync();
            Assert.That(book.ImageData, Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(book.BookAuthors.Single().AuthorId, Is.EqualTo(_authorId));
            Assert.That(book.BookCategories.Single().CategoryId, Is.EqualTo(_categoryId));
            book.Title = "Edited title";
            book.Description = "Edited description";
            await context.SaveChangesAsync();
            context.ClearChangeTracker();
            Assert.That(await importer.ImportAsync(context, _directory), Is.Zero);
            Write("books.json", new[] { Book(_bookId, "The Sea-Wolf"), Book(Guid.NewGuid(), "Martin Eden") });
            Assert.That(await importer.ImportAsync(context, _directory), Is.EqualTo(1));
            context.ClearChangeTracker();
            Assert.That(await context.Books.CountAsync(), Is.EqualTo(2));
            Assert.That(await context.Authors.CountAsync(), Is.EqualTo(1));
            Assert.That(await context.Categories.CountAsync(), Is.EqualTo(1));
            Assert.That((await context.Books.FindAsync(_bookId)).Description, Is.EqualTo("Edited description"));
        });
    }

    [TestCase("reference")]
    [TestCase("duplicate")]
    [TestCase("category-case")]
    [TestCase("missing")]
    [TestCase("empty")]
    [TestCase("path")]
    [TestCase("length")]
    [TestCase("null")]
    public async Task InvalidCatalog_DoesNotWrite(string error)
    {
        switch (error)
        {
            case "reference":
                Write("books.json", new[] { Book(_bookId, "Book", authorId: Guid.NewGuid()) });
                break;
            case "duplicate":
                Write("books.json", new[] { Book(_bookId, "Book"), Book(_bookId, "Other") });
                break;
            case "category-case":
                Write("categories.json", new[] { new { id = _categoryId, title = "Fiction" },
                    new { id = Guid.NewGuid(), title = "FICTION" } });
                break;
            case "missing":
                Write("books.json", new[] { Book(_bookId, "Book", "missing.jpg") });
                break;
            case "empty":
                File.WriteAllBytes(Path.Combine(_directory, "covers", "cover.jpg"), []);
                break;
            case "path":
                Write("books.json", new[] { Book(_bookId, "Book", "../authors.json") });
                break;
            case "length":
                Write("books.json", new[] { Book(_bookId, new string('x', 101)) });
                break;
            case "null":
                File.WriteAllText(Path.Combine(_directory, "books.json"), "[null]");
                break;
        }

        await WithServicesAsync(async (_, db) =>
        {
            var context = (BookActivityContext)db;
            Assert.ThrowsAsync<InvalidDataException>(() => new CatalogImporter().ImportAsync(context, _directory));
            Assert.That(await context.Books.CountAsync(), Is.Zero);
            Assert.That(await context.Authors.CountAsync(), Is.Zero);
            Assert.That(await context.Categories.CountAsync(), Is.Zero);
        });
    }

    [Test]
    public async Task ReportsCollisionWithOriginalNameOfLocalizedAuthor()
    {
        await WithServicesAsync(async (_, db) =>
        {
            var context = (BookActivityContext)db;
            var existing = new Author("Джек", "Лондон") { OriginalName = "Jack London" };
            context.Authors.Add(existing);
            await context.SaveChangesAsync();

            var error = Assert.ThrowsAsync<InvalidDataException>(
                () => new CatalogImporter().ImportAsync(context, _directory));
            Assert.That(error.Message, Does.Contain(existing.Id.ToString()));
            Assert.That(await context.Authors.CountAsync(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task LegacyCollision_ReportsExistingId_WithoutChangingData()
    {
        await WithServicesAsync(async (_, db) =>
        {
            var context = (BookActivityContext)db;
            var existing = new Category("Fiction");
            context.Categories.Add(existing);
            await context.SaveChangesAsync();
            context.ClearChangeTracker();
            var error = Assert.ThrowsAsync<InvalidDataException>(() => new CatalogImporter().ImportAsync(context, _directory));
            Assert.That(error.Message, Does.Contain(existing.Id.ToString()));
            Assert.That(await context.Books.CountAsync(), Is.Zero);
            Assert.That(await context.Authors.CountAsync(), Is.Zero);
            Assert.That(await context.Categories.CountAsync(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Import_StoresOptionalIsbn_AndRejectsInvalidIsbn()
    {
        Write("books.json", new[] { new { id = _bookId, title = "The Sea-Wolf", description = "Description", cover = "cover.jpg", authorIds = new[] { _authorId }, categoryIds = new[] { _categoryId }, isbn = "9780306406157" } });
        await WithServicesAsync(async (_, db) =>
        {
            var context = (BookActivityContext)db;
            Assert.That(await new CatalogImporter().ImportAsync(context, _directory), Is.EqualTo(1));
            context.ClearChangeTracker();
            Assert.That((await context.Books.SingleAsync()).Isbn, Is.EqualTo("9780306406157"));
            Write("books.json", new[] { new { id = Guid.NewGuid(), title = "Other", description = "Description", cover = "cover.jpg", authorIds = new[] { _authorId }, categoryIds = new[] { _categoryId }, isbn = "9780306406158" } });
            Assert.ThrowsAsync<InvalidDataException>(() => new CatalogImporter().ImportAsync(context, _directory));
            Assert.That(await context.Books.CountAsync(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task BundledCatalog_ImportsAndCanBeRepeated()
    {
        await WithServicesAsync(async (_, db) =>
        {
            var context = (BookActivityContext)db;
            var importer = new CatalogImporter();
            var path = Path.Combine(AppContext.BaseDirectory, "SeedData");
            var count = await importer.ImportAsync(context, path);
            Assert.That(count, Is.EqualTo(12));
            Assert.That(await context.Books.CountAsync(), Is.EqualTo(count));
            Assert.That(await context.Authors.CountAsync(), Is.EqualTo(14));
            Assert.That(await context.Categories.CountAsync(), Is.EqualTo(6));
            context.ClearChangeTracker();
            Assert.That(await importer.ImportAsync(context, path), Is.Zero);
        });
    }

    [Test]
    public async Task DatabaseFailureInLaterBatch_RollsBackEntireCatalog()
    {
        Write("books.json", Enumerable.Range(0, 100).Select(i => Book(Guid.NewGuid(), $"Book {i}"))
            .Append(Book(Guid.NewGuid(), "Reject")).ToArray());
        await WithServicesAsync(async (_, db) =>
        {
            var context = (BookActivityContext)db;
            await context.Database.ExecuteSqlRawAsync("ALTER TABLE books ADD CONSTRAINT reject_test_book CHECK (\"Title\" <> 'Reject')");
            Assert.ThrowsAsync<DbUpdateException>(() => new CatalogImporter().ImportAsync(context, _directory));
            context.ClearChangeTracker();
            Assert.That(await context.Books.CountAsync(), Is.Zero);
            Assert.That(await context.Authors.CountAsync(), Is.Zero);
            Assert.That(await context.Categories.CountAsync(), Is.Zero);
        });
    }
}
