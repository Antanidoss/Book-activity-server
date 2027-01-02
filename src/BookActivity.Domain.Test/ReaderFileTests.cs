using System.Text;
using BookActivity.Api.Controllers;
using BookActivity.Common.Test;
using BookActivity.Domain.Commands.ReaderFiles;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using UglyToad.PdfPig.Writer;
using UglyToad.PdfPig.Content;

namespace BookActivity.Domain.Test;

public class ReaderFileTests : BaseTest
{
    private sealed class FragmentedStream(byte[] content) : MemoryStream(content)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, 173)], cancellationToken);
    }

    [Test]
    public async Task AttachingToFinishedBookKeepsItsProgress()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var sender = services.GetRequiredService<MediatR.ISender>();
            var edition = new PublicEdition { Id = Guid.NewGuid(), Source = "test", Content = [1] };
            db.PublicEditions.Add(edition);
            book.PublicEditionId = edition.Id;
            await db.SaveChangesAsync();
            var completed = await sender.Send(new CreateCompletedBook(book.Id, _currentUser.Id));
            var opened = await sender.Send(new CreatePublicBook(book.Id, _currentUser.Id));
            Assert.That(opened.Status, Is.EqualTo(ReaderFileStatus.Ok));
            Assert.That(opened.ActiveBookId, Is.EqualTo(completed.ActiveBookId));
            Assert.That((await db.ActiveBooks.AsNoTracking().SingleAsync()).ReadingFraction, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task PublicEditionIsSharedButReadingStateAndReplacementArePrivate()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var sender = services.GetRequiredService<MediatR.ISender>();
            var start = new CreatePublicBook(book.Id, _currentUser.Id);
            Assert.That((await sender.Send(start)).Status, Is.EqualTo(ReaderFileStatus.NotFound));
            var edition = new PublicEdition { Id = Guid.NewGuid(), Source = "test", Content = [1, 2, 3, 4] };
            db.PublicEditions.Add(edition);
            book.PublicEditionId = edition.Id;
            await db.SaveChangesAsync();

            var missingShelf = await sender.Send(start with
            {
                ShelfIds = [Guid.NewGuid()]
            });
            Assert.That(missingShelf.Status, Is.EqualTo(ReaderFileStatus.MissingShelf));
            Assert.That(await db.ReaderFiles.AnyAsync(), Is.False);
            var created = await sender.Send(start);
            Assert.That(created.Status, Is.EqualTo(ReaderFileStatus.Ok));
            Assert.That((await sender.Send(start)).ActiveBookId, Is.EqualTo(created.ActiveBookId));
            var file = await db.ReaderFiles.AsNoTracking().SingleAsync();
            Assert.That(file.Content, Is.Empty);
            var download = new DownloadReaderFile(created.ActiveBookId, _currentUser.Id, file.Version);
            Assert.That((await sender.Send(download)).File.Content, Is.EqualTo(edition.Content));
            Assert.That((await sender.Send(download with
            {
                Range = (1, 2)
            })).File.Content, Is.EqualTo(new byte[] { 2, 3 }));
            Assert.That((await sender.Send(download with
            {
                UserId = Guid.NewGuid()
            })).Status,
                Is.EqualTo(ReaderFileStatus.NotFound));

            var controller = new ReaderFileController(sender, _currentUser);
            Assert.That(await controller.Upload(created.ActiveBookId, Pdf("valid"), default), Is.TypeOf<OkObjectResult>());
            Assert.That((await sender.Send(start)).Status, Is.EqualTo(ReaderFileStatus.Conflict));
            Assert.That((await sender.Send(download with
            {
                Version = null
            })).File.Content, Is.Not.EqualTo(edition.Content));
            Assert.That((await db.PublicEditions.AsNoTracking().SingleAsync()).Content, Is.EqualTo(edition.Content));
        });
    }

    [Test]
    public async Task UploadRequiresExactDeclaredLengthAndRetryComparesAllBytes()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var sender = services.GetRequiredService<MediatR.ISender>();
            var pdf = Pdf("valid");
            var bytes = new byte[pdf.Length];
            await using var stream = pdf.OpenReadStream();
            await stream.ReadExactlyAsync(bytes);
            Task<ReaderFileResult> Create(byte[] data, long length) =>
                sender.Send(new CreateReaderBook(book.Id, _currentUser.Id,
                    new("book.pdf", length, () => new FragmentedStream(data))));

            Assert.That((await Create(bytes, bytes.Length + 1)).Status, Is.EqualTo(ReaderFileStatus.Invalid));
            Assert.That((await Create(bytes, bytes.Length - 1)).Status, Is.EqualTo(ReaderFileStatus.Invalid));
            Assert.That(await db.ActiveBooks.AnyAsync(), Is.False);

            var created = await Create(bytes, bytes.Length);
            Assert.That(created.Status, Is.EqualTo(ReaderFileStatus.Ok));
            var retry = await Create(bytes, bytes.Length);
            Assert.That(retry.Status, Is.EqualTo(ReaderFileStatus.Ok));
            Assert.That(retry.ActiveBookId, Is.EqualTo(created.ActiveBookId));
            Assert.That((await Create(bytes, bytes.Length - 1)).Status, Is.EqualTo(ReaderFileStatus.Conflict));
            Assert.That((await Create(bytes[..^1], bytes.Length)).Status, Is.EqualTo(ReaderFileStatus.Conflict));
            Assert.That((await Create([.. bytes, 0], bytes.Length)).Status, Is.EqualTo(ReaderFileStatus.Conflict));
            bytes[^1] ^= 1;
            Assert.That((await Create(bytes, bytes.Length)).Status, Is.EqualTo(ReaderFileStatus.Conflict));
        });
    }

    private static IFormFile Pdf(string content)
    {
        var builder = new PdfDocumentBuilder();
        for (var i = 0; i < 100; i++)
            builder.AddPage(PageSize.A4);
        var bytes = content == "broken" ? Encoding.ASCII.GetBytes(content) : builder.Build();
        return new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", "book.pdf");
    }

    [Test]
    public async Task OnlyOwnerCanUploadDownloadAndDeleteAndInvalidReplacementPreservesFile()
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            var owner = new ReaderFileController(services.GetRequiredService<MediatR.ISender>(), _currentUser);
            var other = new ReaderFileController(services.GetRequiredService<MediatR.ISender>(), new CurrentUser { Id = Guid.NewGuid() });
            Assert.That(await other.Upload(active.Id, Pdf("%PDF-1.7"), default), Is.InstanceOf<NotFoundResult>());
            Assert.That(await owner.Upload(active.Id, Pdf("%PDF-1.7"), default), Is.InstanceOf<OkObjectResult>());
            var before = await db.ReaderFiles.SingleAsync();
            var version = before.Version;
            Assert.That(await owner.Upload(active.Id, Pdf("broken"), default), Is.InstanceOf<BadRequestObjectResult>());
            Assert.That((await db.ReaderFiles.SingleAsync()).Version, Is.EqualTo(version));
            Assert.That(await other.Download(active.Id, default), Is.InstanceOf<NotFoundResult>());
            Assert.That(await owner.Download(active.Id, default, Guid.NewGuid()), Is.InstanceOf<ConflictResult>());
            Assert.That(await other.Delete(active.Id, version, default), Is.InstanceOf<NotFoundResult>());
            Assert.That(await owner.Upload(active.Id, Pdf("%PDF-2.0"), default), Is.InstanceOf<OkObjectResult>());
            Assert.That(await owner.Delete(active.Id, null, default), Is.InstanceOf<BadRequestResult>());
            Assert.That(await owner.Delete(active.Id, version, default), Is.InstanceOf<ConflictResult>());
            var latestVersion = await db.ReaderFiles.AsNoTracking().Where(f => f.ActiveBookId == active.Id).Select(f => f.Version).SingleAsync();
            Assert.That(latestVersion, Is.Not.EqualTo(version));
            Assert.That(await owner.Delete(active.Id, latestVersion, default), Is.InstanceOf<NoContentResult>());
            Assert.That(await db.ReaderFiles.AnyAsync(), Is.False);
        });
    }
    [Test]
    public async Task ReplacementDoesNotReadOldFileContent()
    {
        await WithServicesAsync(async (_, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 10.0 / 100 };
            db.ActiveBooks.Add(active);
            db.ReaderFiles.Add(new ReaderFile { ActiveBook = active, ActiveBookId = active.Id, Version = Guid.NewGuid(), PositionVersion = Guid.NewGuid(), FileName = "old.pdf", Content = new byte[] { 1, 2, 3 } });
            await db.SaveChangesAsync();
            using (var capture = new SqlCapture(db.Database.GetDbConnection().Database))
            {
                var replacement = Pdf("%PDF-2.0");
                await WithServicesAsync(async (anotherServices, another) =>
                {
                    var controller = new ReaderFileController(anotherServices.GetRequiredService<MediatR.ISender>(), _currentUser);
                    Assert.That(await controller.Upload(active.Id, replacement, default), Is.InstanceOf<OkObjectResult>());
                });
                var selects = capture.Commands.Where(sql => sql.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)).ToArray();
                Assert.That(selects, Is.Not.Empty);
                Assert.That(selects.Any(sql => sql.Contains("\"Content\"", StringComparison.OrdinalIgnoreCase)), Is.False,
                    "Replacing the file must not read the old file bytes.");
            }

            db.ChangeTracker.Clear();
            Assert.That(Encoding.ASCII.GetString((await db.ReaderFiles.SingleAsync()).Content.AsSpan(0, 5)), Is.EqualTo("%PDF-"));
        });
    }

    [Test]
    public async Task SimultaneousFirstUploadsReturnConflictForOneRequest()
    {
        await WithServicesAsync(async (_, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("""
                CREATE FUNCTION delay_reader_insert() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN PERFORM pg_advisory_xact_lock(429874386); RETURN NEW; END; $$;
                CREATE TRIGGER delay_reader_insert BEFORE INSERT ON reader_files FOR EACH ROW EXECUTE FUNCTION delay_reader_insert();
                """);
            await WithServicesAsync(async (firstServices, firstContext) => await WithServicesAsync(async (secondServices, secondContext) =>
            {
                var first = new ReaderFileController(firstServices.GetRequiredService<MediatR.ISender>(), _currentUser);
                var second = new ReaderFileController(secondServices.GetRequiredService<MediatR.ISender>(), _currentUser);
                await using var gate = new NpgsqlConnection(db.Database.GetConnectionString());
                await gate.OpenAsync();
                await using (var lockCommand = new NpgsqlCommand("SELECT pg_advisory_lock(429874386)", gate))
                    await lockCommand.ExecuteNonQueryAsync();
                var pending = Task.WhenAll(first.Upload(active.Id, Pdf("%PDF-1.7"), default), second.Upload(active.Id, Pdf("%PDF-2.0"), default));
                try
                {
                    var waiting = 0;
                    for (var i = 0; i < 200 && waiting < 2; i++)
                    {
                        await using var check = new NpgsqlCommand("SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND database = (SELECT oid FROM pg_database WHERE datname = current_database()) AND objid = 429874386 AND NOT granted", gate);
                        waiting = Convert.ToInt32(await check.ExecuteScalarAsync());
                        if (waiting < 2)
                            await Task.Delay(50);
                    }

                    Assert.That(waiting, Is.EqualTo(2), "Both uploads must reach the insert concurrently.");
                }
                finally
                {
                    await using var unlock = new NpgsqlCommand("SELECT pg_advisory_unlock(429874386)", gate);
                    await unlock.ExecuteNonQueryAsync();
                }

                var results = await pending;
                Assert.That(results.Count(result => result is OkObjectResult), Is.EqualTo(1));
                Assert.That(results.Count(result => result is ConflictResult), Is.EqualTo(1));
            }));
            Assert.That(await db.ReaderFiles.CountAsync(), Is.EqualTo(1));
        });
    }
}
