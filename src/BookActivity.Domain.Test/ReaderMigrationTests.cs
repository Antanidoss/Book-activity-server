using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;
using BookActivity.Domain.Constants;
using BookActivity.Domain.Events.ActiveBookEvent;
using BookActivity.Domain.Interfaces.Hubs;
using BookActivity.Infrastructure.Data.Outbox;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Driver;
using Moq;

namespace BookActivity.Domain.Test;

public class ReaderMigrationTests : BaseTest
{
    protected override void ConfigureServices(IServiceCollection services) => services.Replace(ServiceDescriptor.Singleton(Mock.Of<INotificationsHub>()));
    [Test]
    public async Task MigrationAddsReaderTablesToExistingDatabaseWithoutChangingProgress()
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            await db.Database.ExecuteSqlRawAsync("""CREATE TABLE IF NOT EXISTS "SchemaMigrations" ("Version" integer PRIMARY KEY); INSERT INTO "SchemaMigrations" ("Version") VALUES (6) ON CONFLICT DO NOTHING;""");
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
            await db.Database.ExecuteSqlRawAsync("""CREATE TABLE IF NOT EXISTS "SchemaMigrations" ("Version" integer PRIMARY KEY); INSERT INTO "SchemaMigrations" ("Version") VALUES (6) ON CONFLICT DO NOTHING;""");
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
    [Test]
    public async Task ProgressMigrationKeepsExistingPagesAndAllowsBooksWithoutPages()
    {
        await WithServicesAsync(async (_, context) =>
        {
            var db = (BookActivityContext)context;
            await db.Database.ExecuteSqlRawAsync("""CREATE TABLE IF NOT EXISTS "SchemaMigrations" ("Version" integer PRIMARY KEY); INSERT INTO "SchemaMigrations" ("Version") VALUES (6) ON CONFLICT DO NOTHING;""");
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(100, 42, book.Id, _currentUser.Id);
            db.ActiveBooks.Add(active); await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("""ALTER TABLE "ActiveBooks" DROP COLUMN "ReadingFraction"; ALTER TABLE "ActiveBooks" ALTER COLUMN "TotalNumberPages" SET NOT NULL;""");
            await SchemaMigrations.ApplyAsync(db); await SchemaMigrations.ApplyAsync(db);
            db.ChangeTracker.Clear();
            var restored = await db.ActiveBooks.SingleAsync();
            Assert.That(restored.TotalNumberPages, Is.EqualTo(100));
            Assert.That(restored.NumberPagesRead, Is.EqualTo(42));
            Assert.That(restored.ReadingFraction, Is.EqualTo(.42).Within(.0001));
            restored.TotalNumberPages = null; restored.NumberPagesRead = 0; await db.SaveChangesAsync();
        });
    }

    [Test]
    public async Task RemovesFilelessBooksOnlyOnceAndQueuesProgressRemoval()
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var author = await DbDataCreator.CreateAuthorAsync(db);
            var category = await DbDataCreator.CreateCategoryAsync(db);
            var first = await DbDataCreator.CreateBookAsync(db, title: "Fileless", authorIds: new[] { author.Id }, categoryIds: new[] { category.Id });
            var second = await DbDataCreator.CreateBookAsync(db, title: "With file", authorIds: new[] { author.Id }, categoryIds: new[] { category.Id });
            var old = new ActiveBook(100, 42, first.Id, _currentUser.Id);
            var kept = new ActiveBook(100, 25, second.Id, _currentUser.Id);
            db.ActiveBooks.AddRange(old, kept);
            db.ReaderFiles.Add(new ReaderFile { ActiveBook = kept, ActiveBookId = kept.Id, FileName = "book.pdf", Content = new byte[] { 1 }, Version = Guid.NewGuid(), PositionVersion = Guid.NewGuid() });
            var note = new BookNote("old note", "white", old.Id, "black");
            db.BookNotes.Add(note);
            await db.SaveChangesAsync();
            db.Set<BookNoteLike>().Add(new BookNoteLike(note.Id, _currentUser.Id));
            db.Set<BookNoteDislike>().Add(new BookNoteDislike(note.Id, _currentUser.Id));
            await db.SaveChangesAsync();
            var events = services.GetRequiredService<IMongoDatabase>().GetCollection<UpdateActiveBookEvent>(EventMessageTypeConstants.UpdateActiveBook);
            await events.InsertManyAsync(new[] { new UpdateActiveBookEvent(old.Id, 42, 0, _currentUser.Id, first.Id), new UpdateActiveBookEvent(kept.Id, 25, 0, _currentUser.Id, second.Id) });
            var addedEvents = services.GetRequiredService<IMongoDatabase>().GetCollection<AddActiveBookEvent>(EventMessageTypeConstants.AddActiveBook);
            await addedEvents.InsertManyAsync(new[] { new AddActiveBookEvent(old.Id, 100, 42, first.Id, _currentUser.Id), new AddActiveBookEvent(kept.Id, 100, 25, second.Id, _currentUser.Id) });
            await SchemaMigrations.ApplyAsync(db); await SchemaMigrations.ApplyAsync(db);
            db.ChangeTracker.Clear();
            Assert.That(await db.ActiveBooks.CountAsync(), Is.EqualTo(1));
            Assert.That((await db.ActiveBooks.SingleAsync()).Id, Is.EqualTo(kept.Id));
            Assert.That(await db.BookNotes.CountAsync(), Is.Zero);
            Assert.That(await db.OutboxMessages.CountAsync(m => m.MessageType == "RemoveActiveBookEvent"), Is.EqualTo(1));
            await services.GetRequiredService<OutboxDispatcher>().DispatchAsync();
            Assert.That(await events.CountDocumentsAsync(e => e.AggregateId == old.Id), Is.Zero);
            Assert.That(await events.CountDocumentsAsync(e => e.AggregateId == kept.Id), Is.EqualTo(1));
            Assert.That(await addedEvents.CountDocumentsAsync(e => e.AggregateId == old.Id), Is.Zero);
            Assert.That(await addedEvents.CountDocumentsAsync(e => e.AggregateId == kept.Id), Is.EqualTo(1));
        });
    }
}
