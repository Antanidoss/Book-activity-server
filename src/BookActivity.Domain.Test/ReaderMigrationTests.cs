using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Test;

public class ReaderMigrationTests : BaseTest
{
    [Test]
    public async Task MigrationAddsReaderTablesToExistingDatabaseWithoutChangingProgress()
    {
        await WithServicesAsync(async (_, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(100, 42, book.Id, _currentUser.Id);
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("""DROP TABLE "ReaderNotes"; DROP TABLE "ReaderFiles";""");
            await SchemaMigrations.ApplyAsync(db);
            await SchemaMigrations.ApplyAsync(db);
            db.ReaderFiles.Add(new ReaderFile { ActiveBookId = active.Id, Version = Guid.NewGuid(), PositionVersion = Guid.NewGuid(), FileName = "test.pdf", Content = new byte[] { 1 } });
            db.ReaderNotes.Add(new ReaderNote { Id = Guid.NewGuid(), ActiveBookId = active.Id, Text = "private", UpdatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            Assert.That((await db.ActiveBooks.SingleAsync()).NumberPagesRead, Is.EqualTo(42));
            Assert.That(await db.ReaderFiles.CountAsync(), Is.EqualTo(1));
            Assert.That(await db.ReaderNotes.CountAsync(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task NoteVersionMigrationPreservesExistingNotesAndIsRepeatable()
    {
        await WithServicesAsync(async (_, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(100, 42, book.Id, _currentUser.Id);
            var note = new ReaderNote { Id = Guid.NewGuid(), ActiveBook = active, ActiveBookId = active.Id, Text = "existing note", UpdatedAt = DateTime.UtcNow };
            db.ReaderNotes.Add(note);
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("""ALTER TABLE "ReaderNotes" DROP COLUMN "Version";""");
            await SchemaMigrations.ApplyAsync(db);
            db.ChangeTracker.Clear();
            var restored = await db.ReaderNotes.SingleAsync();
            Assert.That(restored.Text, Is.EqualTo("existing note"));
            Assert.That(restored.Version, Is.Not.EqualTo(Guid.Empty));
            var version = restored.Version;
            await SchemaMigrations.ApplyAsync(db);
            db.ChangeTracker.Clear();
            Assert.That((await db.ReaderNotes.SingleAsync()).Version, Is.EqualTo(version));
        });
    }
}
