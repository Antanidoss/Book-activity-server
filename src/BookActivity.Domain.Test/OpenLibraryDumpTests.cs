using System.IO.Compression;
using BookActivity.Api;
using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Test;

public class OpenLibraryDumpTests : BaseTest
{
    private static readonly DateOnly DumpDate = new(2026, 11, 30);
    private const string AuthorRow = "/type/author\t/authors/OL3A\t1\t2026-01-01T00:00:00\t" +
        """{"key":"/authors/OL3A","name":"Иван Петров"}""";
    private const string WorkRow = "/type/work\t/works/OL1W\t1\t2026-01-01T00:00:00\t" +
        """{"key":"/works/OL1W","authors":[{"author":{"key":"/authors/OL3A"}}],"subjects":["Fantasy fiction"],"description":{"value":"Русская аннотация"}}""";
    private const string EditionRow = "/type/edition\t/books/OL2M\t1\t2026-01-01T00:00:00\t" +
        """{"key":"/books/OL2M","title":"Книга","works":[{"key":"/works/OL1W"}],"languages":[{"key":"/languages/rus"}],"isbn_13":["9780306406157"],"covers":[42],"description":"In English"}""";

    private readonly string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.txt.gz");

    [TearDown]
    public void RemoveDump() => File.Delete(path);

    [Test]
    public async Task JoinsUnorderedRowsAndPreservesExistingBooksOnRerun()
    {
        var foreign = EditionRow.Replace("OL2M", "OL5M").Replace("/rus", "/eng")
            .Replace("In English", new string('x', 150_000));
        WriteDump(AuthorRow, WorkRow, foreign, EditionRow.Replace("rus", @"\u0072us"),
            EditionRow.Replace("OL2M", "OL6M").Replace("Книга", "Второе издание"));
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            var result = await OpenLibraryDumpImporter.ImportAsync(db, path, DumpDate, default);
            Assert.That(result.Editions, Is.EqualTo(3));
            Assert.That(result.Candidates, Is.EqualTo(1));
            Assert.That(result.Added, Is.EqualTo(1));
            db.ChangeTracker.Clear();
            var book = await db.Books.Include(b => b.BookCategories).ThenInclude(c => c.Category)
                .Include(b => b.BookAuthors).ThenInclude(a => a.Author).SingleAsync();
            Assert.That(book.Title, Is.EqualTo("Книга"));
            Assert.That(book.Description, Is.EqualTo("Русская аннотация"));
            Assert.That(book.Isbn, Is.EqualTo("9780306406157"));
            Assert.That(book.OpenLibraryCoverId, Is.EqualTo(42));
            Assert.That(book.BookAuthors.Single().Author.Surname, Is.EqualTo("Петров"));
            Assert.That(book.BookCategories.Single().Category.Title, Is.EqualTo("Фэнтези"));
            Assert.That((await db.OpenLibraryRecords.SingleAsync()).EditionKey, Is.EqualTo("/books/OL2M"));
            var state = await db.OpenLibraryImportStates.SingleAsync();
            Assert.That(state.DiscoverySince, Is.EqualTo(DumpDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)));

            state.PendingCount = 4;
            state.SearchOffset = 12;
            state.IsManualCycle = true;
            state.LastSuccess = DateTime.UtcNow;
            state.DiscoveryHead = DateTime.UtcNow;
            state.DiscoveryBefore = DateTime.UtcNow.AddMinutes(-1);
            book.Description = "Редакторская правка";
            await db.SaveChangesAsync();

            WriteDump(EditionRow.Replace("In English", "Новое описание"), WorkRow, AuthorRow, WorkRow);
            var rerun = await OpenLibraryDumpImporter.ImportAsync(db, path, DumpDate, default);
            Assert.That(rerun.Added, Is.Zero);
            db.ChangeTracker.Clear();
            Assert.That((await db.Books.SingleAsync()).Description, Is.EqualTo("Редакторская правка"));
            state = await db.OpenLibraryImportStates.SingleAsync();
            Assert.That(state.LastSuccess, Is.EqualTo(DateTime.UnixEpoch));
            Assert.That(state.PendingCount, Is.Zero);
            Assert.That(state.SearchOffset, Is.Zero);
            Assert.That(state.IsManualCycle, Is.Null);
            Assert.That(state.DiscoveryHead, Is.Null);
            Assert.That(state.DiscoveryBefore, Is.Null);
        });
    }

    [TestCase("truncated")]
    [TestCase("bad row")]
    [TestCase("incomplete JSON")]
    [TestCase("missing outer brace")]
    [TestCase("missing authors")]
    public async Task IncompleteArchiveLeavesCheckpointUnchanged(string failure)
    {
        WriteDump(failure switch
        {
            "missing authors" => [EditionRow, WorkRow],
            "bad row" => [EditionRow, WorkRow, AuthorRow, "incomplete"],
            "missing outer brace" => [EditionRow, WorkRow, AuthorRow,
                EditionRow[..EditionRow.IndexOf("{", StringComparison.Ordinal)] + """{"type":{"key":"/type/edition"}"""],
            "incomplete JSON" => [EditionRow, WorkRow, AuthorRow, EditionRow[..^100]],
            _ => [EditionRow, WorkRow, AuthorRow]
        });

        if (failure == "truncated")
        {
            using var file = File.OpenWrite(path);
            file.SetLength(file.Length - 1);
        }

        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            db.OpenLibraryImportStates.Add(new OpenLibraryImportState { Id = 1, SearchOffset = 7 });
            await db.SaveChangesAsync();
            Assert.ThrowsAsync<InvalidDataException>(async () =>
                await OpenLibraryDumpImporter.ImportAsync(db, path, DumpDate, default));
            db.ChangeTracker.Clear();
            var state = await db.OpenLibraryImportStates.SingleAsync();
            Assert.That(state.SearchOffset, Is.EqualTo(7));
            Assert.That(state.DiscoverySince, Is.Null);
        });
    }

    [Test]
    public async Task RerunCompletesInterruptedBatchesWithoutDuplicatingBooks()
    {
        var rows = new List<string> { AuthorRow };
        for (var i = 1; i <= 1_001; i++)
        {
            rows.Add(WorkRow.Replace("OL1W", $"OL{i}W"));
            var edition = EditionRow.Replace("OL1W", $"OL{i}W").Replace("OL2M", $"OL{i}M");
            rows.Add(i == 1_001 ? edition.Replace("Книга", "Другая книга") : edition);
        }

        WriteDump(rows.ToArray());
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            void Interrupt(object sender, SavingChangesEventArgs args)
            {
                if (db.Books.Local.Any(b => b.Title == "Другая книга"))
                {
                    throw new OperationCanceledException();
                }
            }

            db.SavingChanges += Interrupt;
            Assert.ThrowsAsync<OperationCanceledException>(async () =>
                await OpenLibraryDumpImporter.ImportAsync(db, path, DumpDate, default));
            db.SavingChanges -= Interrupt;
            Assert.That(await db.Books.CountAsync(), Is.EqualTo(1));
            Assert.That(await db.OpenLibraryImportStates.AnyAsync(), Is.False);

            var result = await OpenLibraryDumpImporter.ImportAsync(db, path, DumpDate, default);
            Assert.That(result.Added, Is.EqualTo(1));
            Assert.That(await db.Books.CountAsync(), Is.EqualTo(2));
            Assert.That(await db.Authors.CountAsync(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task ActiveWorkerPreventsArchiveWrites()
    {
        WriteDump(EditionRow, WorkRow, AuthorRow);
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            db.OpenLibraryImportStates.Add(new OpenLibraryImportState
            {
                Id = 1,
                LeaseId = Guid.NewGuid(),
                LeaseUntil = DateTime.UtcNow.AddMinutes(10)
            });
            await db.SaveChangesAsync();

            Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await OpenLibraryDumpImporter.ImportAsync(db, path, DumpDate, default));
            Assert.That(await db.Books.AnyAsync(), Is.False);
        });
    }

    private void WriteDump(params string[] rows)
    {
        using var file = File.Create(path);
        using var gzip = new GZipStream(file, CompressionMode.Compress);
        using var writer = new StreamWriter(gzip);
        foreach (var row in rows)
        {
            writer.WriteLine(row);
        }
    }
}
