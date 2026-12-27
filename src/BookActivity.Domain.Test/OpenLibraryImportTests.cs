using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Initialization;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Test;

public class OpenLibraryImportTests : BaseTest
{
    [Test]
    public Task LookupNarrowsCandidatesByNameEvenWhenLengthsMatch() =>
        WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            db.Books.Add(new Book("Книга Σ", "", [], [new BookAuthor(new Author("Лев", "Мир"))]));
            db.Books.Add(new Book("Цвет Kırmızı", "", [], []));
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            using var sql = new SqlCapture(db.Database.GetDbConnection().Database);
            await WithServicesAsync(async (_, other) =>
            {
                var result = await OpenLibraryCatalogImporter.ImportPageAsync((BookActivityContext)other,
                    [Document(1, "КНИГА ς").ToBook(), Document(2, "Другая").ToBook(),
                        Document(3, "Цвет Kırmızı").ToBook()], [1], 3, default);
                Assert.That(result.Added, Is.EqualTo(1));
            });
            Assert.That(sql.Commands, Has.Some.Contains("\"TitleKey\" = ANY"));
            Assert.That(sql.Commands, Has.Some.Contains("\"NameKey\" = ANY"));
        });

    [Test]
    public async Task LocalizedAuthorStillMatchesByKeyAndPreventsDuplicateOriginalNames()
    {
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            var author = new Author("Джейн", "Остин")
            {
                OpenLibraryAuthorKey = "/authors/OL1A",
                OriginalName = "Jane Austen"
            };
            db.Authors.Add(author);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var otherKey = Document(1, "Дубль") with
            {
                AuthorKeys = ["OL2A"],
                AuthorNames = ["JANE AUSTEN"]
            };
            var sameKey = Document(2, "Эмма") with
            {
                AuthorKeys = ["OL1A"],
                AuthorNames = ["Jane Austen"]
            };

            await OpenLibraryCatalogImporter.ImportPageAsync(
                db, [otherKey.ToBook(), sameKey.ToBook()], [1], 2, default);
            await db.SaveChangesAsync();

            Assert.That(await db.Books.Select(b => b.Title).SingleAsync(), Is.EqualTo("Эмма"));
            Assert.That(await db.Authors.Select(a => a.Id).SingleAsync(), Is.EqualTo(author.Id));
        });
    }

    [Test, Category("ReaderCatalogSearchAudit")]
    public async Task TrimsEditionTitleBeforeCheckingTheCatalogLengthLimit()
    {
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            var title = new string('Я', Book.MaxTitleLength);
            var control = Document(1, title).ToBook();
            Assert.That(control?.Title, Is.EqualTo(title));
            Assert.That(Document(3, $" {title}Я ").ToBook(), Is.Null);
            var padded = Document(2, $" {title} ").ToBook();
            var (added, _) = await OpenLibraryCatalogImporter.ImportPageAsync(db, [padded], [1], 1, default);
            await db.SaveChangesAsync();
            Assert.That(added, Is.EqualTo(1));
            Assert.That(await db.Books.Select(b => b.Title).SingleAsync(), Is.EqualTo(title));
        });
    }

    [Test, Category("FollowupAudit")]
    public async Task ImportsRussianAuthorNameSeparatedByNonBreakingSpace()
    {
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            var control = Document(1, "Первая") with
            {
                AuthorKeys = ["OL1A"],
                AuthorNames = ["Лев Толстой"]
            };
            var first = await OpenLibraryCatalogImporter.ImportPageAsync(db, [control.ToBook()], [1], 1, default);
            await db.SaveChangesAsync();
            Assert.That(first.Added, Is.EqualTo(1));
            db.ChangeTracker.Clear();

            var source = Document(2, "Вторая") with
            {
                AuthorKeys = ["OL1A"],
                AuthorNames = ["Лев\u00a0Толстой"]
            };
            var (added, _) = await OpenLibraryCatalogImporter.ImportPageAsync(db, [source.ToBook()], [1], 1, default);
            await db.SaveChangesAsync();

            Assert.That(added, Is.EqualTo(1));
            Assert.That(await db.Authors.Select(a => a.Surname).SingleAsync(), Is.EqualTo("Толстой"));
        });
    }

    [Test]
    public async Task ImportsValidEditionIsbnAndFillsMissingValuesWithoutOverwriting()
    {
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            var json = """{"key":"/works/OL1W","author_key":["OL1A"],"author_name":["Иван Иванов"],"editions":{"docs":[{"key":"/books/OL1M","title":"Книга","language":["rus"],"isbn":["bad", "9780306406157"]}]}}""";
            var document = System.Text.Json.JsonSerializer.Deserialize<OpenLibrarySearchDocument>(json,
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
            var invalid = System.Text.Json.JsonSerializer.Deserialize<OpenLibrarySearchDocument>(
                json.Replace("9780306406157", "9780306406158"),
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
            Assert.That(invalid.ToBook()!.Isbn, Is.Null);
            Assert.That(Document(2, "Другая").ToBook()!.Isbn, Is.Null);
            await OpenLibraryCatalogImporter.ImportPageAsync(db, [document.ToBook()], [1], 1, default);
            await db.SaveChangesAsync();
            var book = await db.Books.SingleAsync();
            Assert.That(book.Isbn, Is.EqualTo("9780306406157"));

            book.Isbn = null;
            await OpenLibraryCatalogImporter.ImportPageAsync(db, [document.ToBook()], [1], 0, default);
            Assert.That(book.Isbn, Is.EqualTo("9780306406157"));
            book.Isbn = "0306406152";
            await OpenLibraryCatalogImporter.ImportPageAsync(db, [document.ToBook()], [1], 0, default);
            Assert.That(book.Isbn, Is.EqualTo("0306406152"));
        });
    }

    internal static OpenLibrarySearchDocument Document(int id, string title, int? cover = null) =>
        new($"/works/OL{id}W", ["OL1A", "OL2A"], ["Иван Иванов", "Пётр Петров"],
            new([new($"/books/OL{id}M", title, ["rus"], cover)]));

    [Test]
    public async Task RequiresRussianEditionAndUnambiguousIdentifiers()
    {
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            var first = Document(1, "Первая");
            var foreign = first with
            {
                Editions = new([new("/books/OL1M", "Первая", ["eng"], null)])
            };
            var page = new[] { foreign, Document(2, "Transliterated"), first with { AuthorKeys = [] },
                first with { Key = "/works/invalid" }, first, first, Document(3, "первая"),
                first with { Key = "/works/OL4W" }, Document(5, "Вторая") };

            var (added, consumed) = await OpenLibraryCatalogImporter.ImportPageAsync(db, page.Select(d => d.ToBook()).ToArray(), [1], 2, CancellationToken.None);
            await db.SaveChangesAsync();
            Assert.That(added, Is.EqualTo(2));
            Assert.That(consumed, Is.EqualTo(page.Length));
            Assert.That(await db.Authors.CountAsync(), Is.EqualTo(2));
            Assert.That(await db.OpenLibraryRecords.CountAsync(), Is.EqualTo(2));
            Assert.That(await db.Books.CountAsync(b => b.BookAuthors.Count() == 2), Is.EqualTo(2));
        });
    }

    [Test]
    public async Task RefreshesSameEditionAndOverwritesEditorialTitle()
    {
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            var first = Document(1, "Книга", 11);
            await OpenLibraryCatalogImporter.ImportPageAsync(db, [first.ToBook()], [1], 1, CancellationToken.None);
            await db.SaveChangesAsync();
            var book = await db.Books.SingleAsync();
            book.Description = "Описание из предыдущего импорта";
            await db.SaveChangesAsync();

            var update = Document(1, "Новое название", 22);
            await OpenLibraryCatalogImporter.ImportPageAsync(db, [update.ToBook()], [1], 0, CancellationToken.None);
            await db.SaveChangesAsync();
            Assert.That(book.Title, Is.EqualTo("Новое название"));
            Assert.That(book.OpenLibraryCoverId, Is.EqualTo(22));
            book.OpenLibraryCoverId = null;
            book.Title = "Редакторское название";
            await db.SaveChangesAsync();
            await OpenLibraryCatalogImporter.ImportPageAsync(db, [first.ToBook()], [1], 0, CancellationToken.None);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var saved = await db.Books.SingleAsync();
            Assert.That(saved.Description, Is.EqualTo("Описание из предыдущего импорта"));
            Assert.That(saved.Title, Is.EqualTo("Книга"));
            Assert.That(saved.OpenLibraryCoverId, Is.EqualTo(11));
        });
    }

    [Test]
    public async Task RefreshPreservesEditsUntilSourceChangesAndRetainsEditorId()
    {
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            var source = Document(1, "Книга").ToBook()!;
            source.Description = "Исходное описание";
            await OpenLibraryCatalogImporter.ImportPageAsync(db, [source], [1], 1, default);
            await db.SaveChangesAsync();
            var book = await db.Books.SingleAsync();
            var editorId = Guid.NewGuid();
            book.Title = "Название редактора";
            book.Description = "Описание редактора";
            book.LastEditedByAdminId = editorId;
            await db.SaveChangesAsync();

            await OpenLibraryCatalogImporter.ImportPageAsync(db, [source], [1], 0, default);
            await db.SaveChangesAsync();
            Assert.That(book.Title, Is.EqualTo("Название редактора"));
            Assert.That(book.Description, Is.EqualTo("Описание редактора"));

            var changed = Document(1, "Новое название").ToBook()!;
            changed.Description = "Новое описание";
            await OpenLibraryCatalogImporter.ImportPageAsync(db, [changed], [1], 0, default);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            book = await db.Books.SingleAsync();
            Assert.That(book.Title, Is.EqualTo("Новое название"));
            Assert.That(book.Description, Is.EqualTo("Новое описание"));
            Assert.That(book.LastEditedByAdminId, Is.EqualTo(editorId));
        });
    }

    [Test]
    public async Task MapsSubjectsAndRefreshesEditorialCategoriesWhenSourceChanges()
    {
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            var fantasy = new Category("Fantasy");
            db.Categories.Add(fantasy);
            await db.SaveChangesAsync();
            var document = Document(1, "Первая") with
            {
                Subjects = ["Fantasy fiction", " fantasy ", "Fiction", "London"]
            };
            var second = Document(2, "Вторая") with
            {
                Subjects = ["Sherlock Holmes", "Large type books"]
            };

            async Task Import(int limit, params OpenLibrarySearchDocument[] docs)
            {
                await OpenLibraryCatalogImporter.ImportPageAsync(db, docs.Select(d => d.ToBook()).ToArray(), [1], limit, default);
                await db.SaveChangesAsync();
                db.ChangeTracker.Clear();
            }

            async Task<string[]> Titles(string bookTitle) => await db.Books.Where(b => b.Title == bookTitle)
                .SelectMany(b => b.BookCategories.Select(c => c.Category.Title)).OrderBy(t => t).ToArrayAsync();

            await Import(2, document, second);
            Assert.That(await Titles("Первая"), Is.EqualTo(new[] { "Fantasy" }));
            Assert.That(await Titles("Вторая"), Is.Empty);
            Assert.That(await db.Categories.CountAsync(), Is.EqualTo(1));

            var legacy = new Category("Книги");
            var book = await db.Books.SingleAsync(b => b.Title == "Вторая");
            db.Add(new BookCategory(legacy) { BookId = book.Id });
            var record = await db.OpenLibraryRecords.SingleAsync(r => r.BookId == book.Id);
            record.SourceCategoryIds = null;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            await Import(0, second);
            Assert.That(await Titles("Вторая"), Is.EqualTo(new[] { "Книги" }));

            second = second with
            {
                Subjects = ["Mystery fiction", "Detective and mystery fiction"]
            };
            await Import(0, document with
            {
                Subjects = null
            }, second, second);
            Assert.That(await Titles("Вторая"), Is.EqualTo(new[] { "Детективы" }));
            Assert.That(await Titles("Первая"), Is.EqualTo(new[] { "Fantasy" }));

            db.Add(new BookCategory(fantasy.Id) { BookId = book.Id });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            await Import(0, second);
            Assert.That(await Titles("Вторая"), Is.EquivalentTo(new[] { "Fantasy", "Детективы" }));
            await Import(0, second with
            {
                Subjects = ["Science fiction"]
            }, document with
            {
                Subjects = ["Science fiction"]
            });
            Assert.That(await Titles("Вторая"), Is.EqualTo(new[] { "Научная фантастика" }));
            Assert.That(await Titles("Первая"), Is.EqualTo(new[] { "Научная фантастика" }));
        });
    }

    [Test]
    public async Task DetectsUnlinkedCyrillicTitleAndAuthorAcrossPagesRegardlessOfDatabaseCollation()
    {
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            var author = new Author("Ёлка", "Чёрный");
            db.Add(new Book("КнИга 📖", "Описание", [1], [new BookAuthor(author)]));
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            var duplicateTitle = Document(1, "КНИГА 📖").ToBook();
            var ambiguousAuthor = Document(2, "Другая") with
            {
                AuthorKeys = ["OL8A", "OL9A"],
                AuthorNames = ["Новый Автор", "ёЛКа чЁРНЫЙ"]
            };
            var valid = Document(3, "Принятая книга") with
            {
                AuthorKeys = ["OL3A"],
                AuthorNames = ["Новый Автор"]
            };

            var (added, _) = await OpenLibraryCatalogImporter.ImportPageAsync(db,
                [duplicateTitle, ambiguousAuthor.ToBook(), valid.ToBook()], [1], 2, default);
            await db.SaveChangesAsync();
            Assert.That(added, Is.EqualTo(1));
            Assert.That(await db.Books.Select(b => b.Title).ToListAsync(),
                Is.EquivalentTo(new[] { "КнИга 📖", "Принятая книга" }));
            Assert.That(await db.Authors.Select(a => a.OpenLibraryAuthorKey).ToListAsync(),
                Is.EquivalentTo(new string[] { null, "/authors/OL3A" }));
        });
    }

    [TestCase(true, 0)]
    [TestCase(false, 1)]
    public async Task RenameReleasesTitleOnlyWhenNoOtherBookUsesIt(bool hasCaseVariant, int expectedAdded)
    {
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            await OpenLibraryCatalogImporter.ImportPageAsync(db, [Document(1, "Книга").ToBook()], [1], 1, default);
            if (hasCaseVariant)
            {
                db.Books.Add(new Book("КНИГА", "Описание", [1], []));
            }

            await db.SaveChangesAsync();

            var page = new[] { Document(1, "Новое название").ToBook(), Document(2, "КНИГА").ToBook() };
            var (added, consumed) = await OpenLibraryCatalogImporter.ImportPageAsync(db, page, [1], 1, default);
            Assert.That(added, Is.EqualTo(expectedAdded));
            Assert.That(consumed, Is.EqualTo(2));
            await db.SaveChangesAsync();
            Assert.That(await db.Books.Select(b => b.Title).ToListAsync(),
                Is.EquivalentTo(new[] { "Новое название", "КНИГА" }));
        });
    }

    [TestCase("Drama", "Fiction", "Художественная литература")]
    [TestCase("Biography", "Adventure stories", "Приключения")]
    [TestCase("Poetry", "Adventure fiction", "Приключения")]
    [TestCase("English drama (Tragedy)", "Historical fiction", "Пьесы")]
    [TestCase("Literary memoir", "Science fiction", "Биографии и мемуары")]
    public void InterpretsOnlyExplicitGenreHeadings(string subject, string other, string expected)
    {
        var source = Document(1, "Книга") with
        {
            Subjects = [subject, other]
        };
        Assert.That(source.ToBook()!.Categories, Is.EqualTo(new[] { expected }));
    }

    [Test]
    public async Task RefreshReplacingOnlyTheCoverChangesItsUrl()
    {
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            var original = Document(1, "Книга", 42).ToBook();
            await OpenLibraryCatalogImporter.ImportPageAsync(db, [original], [1], 1, default);
            await db.SaveChangesAsync();
            var book = await db.Books.SingleAsync();
            book.ImageData = [2];
            book.OpenLibraryCoverId = null;
            await db.SaveChangesAsync();
            var previous = BookCover.Url(book.Id, book.TimeOfCreation, book.TimeOfUpdate);

            await OpenLibraryCatalogImporter.ImportPageAsync(db, [Document(1, "Книга").ToBook()], [1], 0, default);
            await db.SaveChangesAsync();
            var saved = await db.Books.AsNoTracking().SingleAsync();
            Assert.That(saved.ImageData, Is.EqualTo(new byte[] { 1 }));
            Assert.That(BookCover.Url(saved.Id, saved.TimeOfCreation, saved.TimeOfUpdate), Is.Not.EqualTo(previous));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task RefreshRemovesWithdrawnSourceCoverAndRecognizesLegacyPlaceholder(bool editedCover)
    {
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            var source = Document(1, "Книга", 42).ToBook()!;
            source.Description = "Первоначальная аннотация";
            await OpenLibraryCatalogImporter.ImportPageAsync(db, [source], [1], 1, default);
            await db.SaveChangesAsync();
            var book = await db.Books.SingleAsync();
            book.Description = "Описание отсутствует.";
            if (editedCover)
            {
                book.ImageData = [9];
                book.OpenLibraryCoverId = null;
                await db.SaveChangesAsync();
                await OpenLibraryCatalogImporter.ImportPageAsync(db, [source], [1], 0, default);
                Assert.That(book.ImageData, Is.EqualTo(new byte[] { 9 }));
                Assert.That(book.OpenLibraryCoverId, Is.Null);
            }

            await db.SaveChangesAsync();

            var refreshed = Document(1, "Книга").ToBook()!;
            refreshed.Description = "Доступная русская аннотация";
            await OpenLibraryCatalogImporter.ImportPageAsync(db, [refreshed], [1], 0, default);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var saved = await db.Books.SingleAsync();
            Assert.That((await db.OpenLibraryRecords.SingleAsync()).CoverId, Is.Null);
            Assert.That(saved.Description, Is.EqualTo(refreshed.Description));
            Assert.That(saved.ImageData, Is.EqualTo(new byte[] { 1 }));
            Assert.That(saved.OpenLibraryCoverId, Is.Null);
        });
    }

    [TestCase("Роман [книга](https://openlibrary.org/works/OL262438W)", true)]
    [TestCase("English [book](https://example.org/русская-длинная-ссылка-на-книгу)", false)]
    public void DetectsLanguageFromProseOutsideWebAddresses(string description, bool russian)
    {
        Assert.That(OpenLibraryBook.HasRussianDescription(description), Is.EqualTo(russian));
    }

    [TestCase("Original English description", false, "Описание на русском пока отсутствует.")]
    [TestCase("Описание отсутствует.", false, "Описание на русском пока отсутствует.")]
    [TestCase("Описание старого издания", false, "Описание старого издания")]
    [TestCase("Original English description", true, "Original English description")]
    public async Task MissingTranslationReplacesOnlyUneditedForeignSourceText(string previous, bool edited, string expected)
    {
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            var source = Document(1, "Книга").ToBook()!;
            await OpenLibraryCatalogImporter.ImportPageAsync(db, [source], [1], 1, default);
            await db.SaveChangesAsync();
            var record = await db.OpenLibraryRecords.SingleAsync();
            var book = await db.Books.SingleAsync();
            record.SourceDescription = previous;
            book.Description = edited ? "Редакторское описание" : previous;
            await db.SaveChangesAsync();
            await OpenLibraryCatalogImporter.ImportPageAsync(db, [source], [1], 0, default);
            await db.SaveChangesAsync();
            Assert.That(book.Description, Is.EqualTo(edited ? "Редакторское описание" : expected));
            Assert.That(record.SourceDescription, Is.EqualTo(previous));

            source.Description = "Новая аннотация издания.";
            await OpenLibraryCatalogImporter.ImportPageAsync(db, [source], [1], 0, default);
            await db.SaveChangesAsync();
            Assert.That(book.Description, Is.EqualTo(source.Description));
        });
    }
}
