using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using BookActivity.Domain.Events.ActiveBookEvent;
using BookActivity.Domain.Models;
using System.Linq;

namespace BookActivity.Infrastructure.Data.EF;

// Versioned additive migrations for databases originally created with EnsureCreated.
public static class SchemaMigrations
{
    public static async Task ApplyAsync(BookActivityContext db, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await DatabaseLock.AcquireAsync(db, 72431002, cancellationToken);
        var provider = db.Database.IsNpgsql() ? "postgresql" : "sqlserver";
        foreach (var migration in new[] { "001-outbox", "002-audit-fixes", "003-reader-file", "004-reader-note-version", "005-reader-progress" })
        {
            using var stream = typeof(SchemaMigrations).Assembly.GetManifestResourceStream(
                $"BookActivity.Infrastructure.Data.Migrations.{migration}.{provider}.sql");
            using var reader = new StreamReader(stream);
            await db.Database.ExecuteSqlRawAsync(await reader.ReadToEndAsync(cancellationToken), cancellationToken);
        }
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = provider == "postgresql" ? "SELECT COUNT(*) FROM \"SchemaMigrations\" WHERE \"Version\" = 6" : "SELECT COUNT(*) FROM [SchemaMigrations] WHERE [Version] = 6";
        if (System.Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) == 0)
        {
            var withoutFiles = await db.ActiveBooks.Where(book => !db.ReaderFiles.Any(file => file.ActiveBookId == book.Id)).ToListAsync(cancellationToken);
            var ids = withoutFiles.Select(book => book.Id).ToArray();
            var noteIds = db.BookNotes.Where(note => ids.Contains(note.ActiveBookId)).Select(note => note.Id);
            await db.Set<BookNoteLike>().Where(like => noteIds.Contains(like.BookNoteId)).ExecuteDeleteAsync(cancellationToken);
            await db.Set<BookNoteDislike>().Where(dislike => noteIds.Contains(dislike.BookNoteId)).ExecuteDeleteAsync(cancellationToken);
            await db.BookNotes.Where(note => ids.Contains(note.ActiveBookId)).ExecuteDeleteAsync(cancellationToken);
            foreach (var book in withoutFiles) db.OutboxMessages.Add(OutboxMessage.Create(new RemoveActiveBookEvent(book.Id, book.UserId)));
            await db.ActiveBooks.Where(book => ids.Contains(book.Id)).ExecuteDeleteAsync(cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await db.Database.ExecuteSqlRawAsync(provider == "postgresql" ? "INSERT INTO \"SchemaMigrations\" (\"Version\") VALUES (6)" : "INSERT INTO [SchemaMigrations] ([Version]) VALUES (6)", cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }
}
