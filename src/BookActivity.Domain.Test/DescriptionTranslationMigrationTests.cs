using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Test;

public class DescriptionTranslationMigrationTests : BaseTest
{
    [Test]
    public async Task MigratesKnownTranslationsAndKeepsEditorialText()
    {
        const string translation = "Русская аннотация";
        const string legacy = "Машинный перевод\n\n" + translation;

        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            var translated = new Book("Перевод", translation, [1], []) { IsDescriptionMachineTranslated = true };
            var edited = new Book("Правка", "Свой текст", [1], []) { DescriptionEditedByAdmin = true };
            var native = new Book("Оригинал", legacy, [1], []);
            var full = new Book("Длинный перевод", new string('я', Book.MaxDescriptionLength), [1], [])
            {
                IsDescriptionMachineTranslated = true
            };
            db.Books.AddRange(translated, edited, native, full);
            foreach (var book in new[] { translated, edited, full })
                db.OpenLibraryRecords.Add(new OpenLibraryRecord
                {
                    BookId = book.Id,
                    WorkKey = book.Id.ToString(),
                    SourceTitle = book.Title,
                    SourceDescription = book == full ? full.Description : translation,
                    TranslationOriginal = "Source text"
                });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            await db.Database.MigrateAsync("20261209075159_TrackOpenLibraryCategories");
            var oldText = await db.Books.Where(b => b.Id == translated.Id).Select(b => b.Description).SingleAsync();
            Assert.That(oldText, Is.EqualTo(legacy));
            Assert.That(await db.Books.Where(b => b.Id == full.Id).Select(b => b.Description).SingleAsync(),
                Is.EqualTo(full.Description));

            await db.Database.MigrateAsync();
            var books = await db.Books.AsNoTracking().ToDictionaryAsync(b => b.Id);
            Assert.That(books[translated.Id].IsDescriptionMachineTranslated, Is.True);
            Assert.That(books[translated.Id].Description, Is.EqualTo(translation));
            Assert.That(books[edited.Id].IsDescriptionMachineTranslated, Is.False);
            Assert.That(books[edited.Id].Description, Is.EqualTo(edited.Description));
            Assert.That(books[native.Id].IsDescriptionMachineTranslated, Is.False);
            Assert.That(books[native.Id].Description, Is.EqualTo(legacy));
            Assert.That(books[full.Id].IsDescriptionMachineTranslated, Is.True);
            Assert.That(books[full.Id].Description, Is.EqualTo(full.Description));
            Assert.That(await db.OpenLibraryRecords.Where(r => r.BookId != full.Id)
                .AllAsync(r => r.SourceDescription == translation), Is.True);
            Assert.That(await db.OpenLibraryRecords.Where(r => r.BookId == full.Id).Select(r => r.SourceDescription)
                .SingleAsync(), Is.EqualTo(full.Description));
        });
    }
}
