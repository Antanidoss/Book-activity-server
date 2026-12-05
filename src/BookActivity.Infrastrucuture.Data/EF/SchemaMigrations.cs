using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using BookActivity.Domain.Events.ActiveBookEvent;
using BookActivity.Domain.Models;
using System.Linq;
using System;
using UglyToad.PdfPig;

namespace BookActivity.Infrastructure.Data.EF;

// Versioned additive migrations for databases originally created with EnsureCreated.
public static class SchemaMigrations
{
    public static async Task ApplyAsync(BookActivityContext db, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await DatabaseLock.AcquireAsync(db, 72431002, cancellationToken);
        var provider = db.Database.IsNpgsql() ? "postgresql" : "sqlserver";
        foreach (var migration in new[] { "001-outbox", "002-audit-fixes", "003-reader-file", "004-reader-note-version", "005-reader-progress", "007-quote-flag", "008-quote-location", "009-wanted-books" })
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
            var pdfIds = await db.ReaderFiles.AsNoTracking().Where(file => file.FileName.ToLower().EndsWith(".pdf"))
                .Select(file => file.ActiveBookId).ToListAsync(cancellationToken);
            foreach (var id in pdfIds)
            {
                var file = await db.ReaderFiles.AsNoTracking().Where(reader => reader.ActiveBookId == id)
                    .Select(reader => new { reader.Content, reader.ActiveBook.NumberPagesRead }).SingleAsync(cancellationToken);
                try
                {
                    using var pdf = PdfDocument.Open(file.Content);
                    if (pdf.NumberOfPages > 0)
                    {
                        var fraction = System.Math.Clamp((double)file.NumberPagesRead / pdf.NumberOfPages, 0, 1);
                        await db.ActiveBooks.Where(book => book.Id == id).ExecuteUpdateAsync(setters => setters.SetProperty(book => book.ReadingFraction, fraction), cancellationToken);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { /* Existing unreadable files keep their previous approximate progress. */ }
            }

            var epubs = await db.ReaderFiles.AsNoTracking().Where(file => file.FileName.ToLower().EndsWith(".epub"))
                .Select(file => new { file.ActiveBookId, file.Position }).ToListAsync(cancellationToken);
            foreach (var epub in epubs)
            {
                var pending = !string.IsNullOrEmpty(epub.Position);
                await db.ActiveBooks.Where(book => book.Id == epub.ActiveBookId)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(book => book.ReadingFraction, 0).SetProperty(book => book.ProgressRestorePending, pending), cancellationToken);
            }

            var withoutFiles = await db.ActiveBooks.Where(book => !db.ReaderFiles.Any(file => file.ActiveBookId == book.Id)).ToListAsync(cancellationToken);
            var ids = withoutFiles.Select(book => book.Id).ToArray();
            var noteIds = db.BookNotes.Where(note => ids.Contains(note.ActiveBookId)).Select(note => note.Id);
            await db.Set<BookNoteLike>().Where(like => noteIds.Contains(like.BookNoteId)).ExecuteDeleteAsync(cancellationToken);
            await db.Set<BookNoteDislike>().Where(dislike => noteIds.Contains(dislike.BookNoteId)).ExecuteDeleteAsync(cancellationToken);
            await db.BookNotes.Where(note => ids.Contains(note.ActiveBookId)).ExecuteDeleteAsync(cancellationToken);
            foreach (var book in withoutFiles)
                db.OutboxMessages.Add(OutboxMessage.Create(new RemoveActiveBookEvent(book.Id, book.UserId)));
            await db.ActiveBooks.Where(book => ids.Contains(book.Id)).ExecuteDeleteAsync(cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await db.Database.ExecuteSqlRawAsync(provider == "postgresql" ? "INSERT INTO \"SchemaMigrations\" (\"Version\") VALUES (6)" : "INSERT INTO [SchemaMigrations] ([Version]) VALUES (6)", cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }
}
