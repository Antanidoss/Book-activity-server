using BookActivity.Common.Test;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Initialization;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Test;

public class OpenLibraryImportTests : BaseTest
{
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
    public async Task RefreshesSameEditionAndPreservesEditorialFields()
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
            book.TitleEditedByAdmin = true;
            book.CoverEditedByAdmin = true;
            book.OpenLibraryCoverId = null;
            book.Title = "Редакторское название";
            await db.SaveChangesAsync();
            await OpenLibraryCatalogImporter.ImportPageAsync(db, [first.ToBook()], [1], 0, CancellationToken.None);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var saved = await db.Books.SingleAsync();
            Assert.That(saved.Description, Is.EqualTo("Описание из предыдущего импорта"));
            Assert.That(saved.Title, Is.EqualTo("Редакторское название"));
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
            book.Description = previous;
            book.DescriptionEditedByAdmin = edited;
            await db.SaveChangesAsync();
            await OpenLibraryCatalogImporter.ImportPageAsync(db, [source], [1], 0, default);
            await db.SaveChangesAsync();
            Assert.That(book.Description, Is.EqualTo(expected));
            Assert.That(record.SourceDescription, Is.EqualTo(previous));

            source.Description = "Новая аннотация издания.";
            await OpenLibraryCatalogImporter.ImportPageAsync(db, [source], [1], 0, default);
            await db.SaveChangesAsync();
            Assert.That(book.Description, Is.EqualTo(edited ? previous : source.Description));
        });
    }
}
