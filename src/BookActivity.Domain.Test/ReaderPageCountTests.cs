using BookActivity.Api.Controllers;
using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig.Writer;
using UglyToad.PdfPig.Content;
using System.IO.Compression;

namespace BookActivity.Domain.Test;

public class ReaderPageCountTests : BaseTest
{
    internal static IFormFile Pdf(int pages)
    {
        var builder = new PdfDocumentBuilder();
        for (var i = 0; i < pages; i++)
            builder.AddPage(PageSize.A4);
        var bytes = builder.Build();
        return new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", "book.pdf");
    }

    [Test]
    public async Task UploadPdfKeepsProgressAndStoresPageCount()
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 10.0 / 100 };
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            var sender = services.GetRequiredService<MediatR.ISender>();
            Assert.That(await new ReaderFileController(sender, _currentUser).Upload(active.Id, Pdf(20), default), Is.InstanceOf<OkObjectResult>());
            db.ChangeTracker.Clear();
            var saved = await db.ActiveBooks.SingleAsync();
            var file = await db.ReaderFiles.SingleAsync();
            Assert.That(saved.ReadingFraction, Is.EqualTo(.1).Within(.00001));
            Assert.That(file.PageCount, Is.EqualTo(20));
            Assert.That(file.Position, Is.Null);
            Assert.That(await db.ReadingEvents.CountAsync(), Is.Zero);

            Assert.That(await new ReaderPositionController(sender, _currentUser).Put(active.Id,
                new PositionUpdate(file.Version, file.PositionVersion, "page:11", .55, 11), default), Is.InstanceOf<OkObjectResult>());
            db.ChangeTracker.Clear();
            var progress = await db.ReadingEvents.SingleAsync(message => message.ProgressDelta.HasValue);
            Assert.That(progress.ProgressDelta, Is.EqualTo(.45).Within(.00001));
        });
    }

    [Test]
    public async Task UploadPdfDoesNotReduceAlreadyHigherProgress()
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = .8 };
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            var controller = new ReaderFileController(services.GetRequiredService<MediatR.ISender>(), _currentUser);
            Assert.That(await controller.Upload(active.Id, Pdf(20), default), Is.InstanceOf<OkObjectResult>());
            db.ChangeTracker.Clear();
            Assert.That((await db.ActiveBooks.SingleAsync()).ReadingFraction, Is.EqualTo(.8).Within(.00001));
            Assert.That(await db.ReadingEvents.CountAsync(), Is.Zero);
        });
    }

    [Test]
    public async Task UploadPdfRejectsProgressChangedDuringFileRead()
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 10.0 / 100 };
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            using var buffer = new MemoryStream();
            await Pdf(20).CopyToAsync(buffer);
            var bytes = buffer.ToArray();
            await WithServicesAsync(async (_, otherContext) =>
            {
                var upload = new BookActivity.Domain.Commands.ReaderFiles.ReaderUpload("book.pdf", bytes.Length, () =>
                {
                    otherContext.ActiveBooks.Where(b => b.Id == active.Id).ExecuteUpdate(setters => setters
                        .SetProperty(b => b.ReadingFraction, .11));
                    return new MemoryStream(bytes);
                });
                var result = await services.GetRequiredService<MediatR.ISender>().Send(
                    new BookActivity.Domain.Commands.ReaderFiles.UploadReaderFile(active.Id, _currentUser.Id, upload, true));
                Assert.That(result.Status, Is.EqualTo(BookActivity.Domain.Commands.ReaderFiles.ReaderFileStatus.Conflict));
            });
            db.ChangeTracker.Clear();
            var saved = await db.ActiveBooks.SingleAsync();
            Assert.That(saved.ReadingFraction, Is.EqualTo(.11).Within(.0001));
            Assert.That(await db.ReaderFiles.CountAsync(), Is.Zero);
        });
    }

    [Test]
    public async Task UploadUpdatesTotalPagesButRejectsLessThanRead()
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 2.0 / 100 };
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            var controller = new ReaderFileController(services.GetRequiredService<MediatR.ISender>(), _currentUser);
            Assert.That(await controller.Upload(active.Id, Pdf(3), default), Is.InstanceOf<OkObjectResult>());
            db.ChangeTracker.Clear();
            var file = await db.ReaderFiles.SingleAsync();
            Assert.That(file.PageCount, Is.EqualTo(3));
            Assert.That(await new ReaderPositionController(services.GetRequiredService<MediatR.ISender>(), _currentUser)
                .Put(active.Id, new PositionUpdate(file.Version, file.PositionVersion, "page:2", .1), default),
                Is.InstanceOf<OkObjectResult>());
            Assert.That(await controller.Upload(active.Id, Pdf(4), default, createOnly: true), Is.InstanceOf<ConflictObjectResult>());
            Assert.That(await controller.Upload(active.Id, Pdf(1), default), Is.InstanceOf<ConflictObjectResult>());
            db.ChangeTracker.Clear();
            Assert.That((await db.ReaderFiles.SingleAsync()).PageCount, Is.EqualTo(3));
            Assert.That(await db.ReaderFiles.CountAsync(), Is.EqualTo(1));
        });
    }

    [Test, Category("BackendLogicAudit")]
    public async Task ReplacingPdfTwiceWithoutReadingKeepsRestoredPage()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var sender = services.GetRequiredService<MediatR.ISender>();
            var files = new ReaderFileController(sender, _currentUser);
            var positions = new ReaderPositionController(sender, _currentUser);
            Assert.That(await files.Create(book.Id, Pdf(4), default), Is.InstanceOf<OkObjectResult>());
            var file = await db.ReaderFiles.AsNoTracking().SingleAsync();
            var activeId = file.ActiveBookId;
            var update = new PositionUpdate(file.Version, file.PositionVersion, "page:2", .5);
            Assert.That(await positions.Put(activeId, update, default), Is.InstanceOf<OkObjectResult>());

            Assert.That(await files.Upload(activeId, Pdf(10), default), Is.InstanceOf<OkObjectResult>());
            Assert.That(await db.ReaderFiles.Select(f => f.Position).SingleAsync(), Is.EqualTo("page:2"));
            Assert.That(await files.Upload(activeId, Pdf(10), default), Is.InstanceOf<OkObjectResult>());

            Assert.That(await db.ReaderFiles.Select(f => f.Position).SingleAsync(), Is.EqualTo("page:2"));
            var replacement = await db.ReaderFiles.AsNoTracking().SingleAsync();
            var backwards = new PositionUpdate(replacement.Version, replacement.PositionVersion, "page:1", .1);
            Assert.That(await positions.Put(activeId, backwards, default), Is.InstanceOf<OkObjectResult>());
            Assert.That(await files.Upload(activeId, Pdf(1), default), Is.InstanceOf<ConflictObjectResult>());
            Assert.That(await files.Upload(activeId, Pdf(2), default), Is.InstanceOf<OkObjectResult>());
            Assert.That(await db.ReaderFiles.Select(f => f.Position).SingleAsync(), Is.EqualTo("page:1"));
            Assert.That(await db.ReadingEvents.CountAsync(), Is.EqualTo(1));
        });
    }

    [TestCase(.75, "page:2", 6)]
    [TestCase(.25, "page:6", 6)]
    [Category("FreshDatabase")]
    public async Task MigrationPreservesLegacyPdfProgress(double fraction, string position, int expected)
    {
        await WithServicesAsync(async (_, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = fraction };
            db.ReaderFiles.Add(new ReaderFile
            {
                ActiveBook = active,
                FileName = "book.pdf",
                Content = [1],
                PageCount = 8,
                Position = position
            });
            await db.SaveChangesAsync();
            await db.Database.MigrateAsync("20261213130433_SeparateUserNames");
            await db.Database.MigrateAsync();

            var file = await db.ReaderFiles.AsNoTracking().SingleAsync();
            Assert.That(file.Position, Is.EqualTo(position));
            Assert.That(file.FarthestPageRead, Is.EqualTo(expected));
        });
    }

    [Test]
    public async Task EpubProgressUsesFractionWithoutCountingPages()
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0 };
            var file = new ReaderFile { ActiveBook = active, ActiveBookId = active.Id, Version = Guid.NewGuid(), PositionVersion = Guid.NewGuid(), FileName = "book.epub", Content = new byte[] { 1 } };
            db.ActiveBooks.Add(active);
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();
            var controller = new ReaderPositionController(services.GetRequiredService<MediatR.ISender>(), _currentUser);
            Assert.That(await controller.Put(active.Id, new PositionUpdate(file.Version, file.PositionVersion, "epubcfi(/6/2)", .6), default), Is.InstanceOf<OkObjectResult>());
            db.ChangeTracker.Clear();
            var result = await db.ActiveBooks.SingleAsync();
            Assert.That(file.PageCount, Is.Null);
            Assert.That(result.ReadingFraction, Is.EqualTo(.6).Within(.0001));
            Assert.That((await db.ReadingEvents.SingleAsync()).ProgressDelta, Is.EqualTo(.6).Within(.0001));
        });
    }

    [TestCase(null)]
    [TestCase(60)]
    public async Task EpubWithExistingPageCountDoesNotAddPages(int? page)
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 10.0 / 100 };
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            using var content = new MemoryStream();
            using (var zip = new ZipArchive(content, ZipArchiveMode.Create, true))
            {
                using (var writer = new StreamWriter(zip.CreateEntry("mimetype").Open()))
                    writer.Write("application/epub+zip");
                using (var writer = new StreamWriter(zip.CreateEntry("META-INF/container.xml").Open()))
                    writer.Write("<container><rootfiles><rootfile full-path=\"book.opf\"/></rootfiles></container>");
                using (var writer = new StreamWriter(zip.CreateEntry("book.opf").Open()))
                    writer.Write("<package><metadata/><manifest><item id=\"chapter\" href=\"chapter.xhtml\"/></manifest><spine><itemref idref=\"chapter\"/></spine></package>");
                using (var writer = new StreamWriter(zip.CreateEntry("chapter.xhtml").Open()))
                    writer.Write("<html xmlns=\"http://www.w3.org/1999/xhtml\"><head/><body>text</body></html>");
            }

            content.Position = 0;
            var upload = new FormFile(content, 0, content.Length, "file", "book.EPUB");
            var sender = services.GetRequiredService<MediatR.ISender>();
            Assert.That(await new ReaderFileController(sender, _currentUser).Upload(active.Id, upload, default), Is.InstanceOf<OkObjectResult>());
            var file = await db.ReaderFiles.AsNoTracking().SingleAsync();
            Assert.That(await new ReaderPositionController(sender, _currentUser).Put(active.Id,
                new PositionUpdate(file.Version, file.PositionVersion, "epubcfi(/6/2)", .6, page), default), Is.InstanceOf<OkObjectResult>());
            db.ChangeTracker.Clear();
            var result = await db.ActiveBooks.SingleAsync();
            Assert.That(file.PageCount, Is.Null);
            Assert.That(result.ReadingFraction, Is.EqualTo(.6).Within(.0001));
            Assert.That(await db.ReadingEvents.CountAsync(), Is.EqualTo(1));
        });
    }
    [Test]
    public async Task CanCreateBookWithoutPageCount()
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var mediator = services.GetRequiredService<BookActivity.Domain.Interfaces.IMediatorHandler>();
            var command = new BookActivity.Domain.Commands.ActiveBookCommands.AddActiveBook.AddActiveBookCommand
            {
                BookId = book.Id,
                UserId = _currentUser.Id
            };
            var result = await mediator.SendCommandAsync(command, default);
            Assert.That(result.IsValid, Is.True, string.Join(", ", result.Errors));
            Assert.That((await db.ActiveBooks.SingleAsync()).ReadingFraction, Is.Zero);
        });
    }

    [Test]
    public async Task StaleProgressCannotOverwriteReaderProgress()
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 2.0 / 100 };
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            await WithServicesAsync(async (_, otherContext) =>
            {
                var other = (BookActivityContext)otherContext;
                var stale = await other.ActiveBooks.SingleAsync();
                Assert.That(await new ReaderFileController(services.GetRequiredService<MediatR.ISender>(), _currentUser).Upload(active.Id, Pdf(3), default), Is.InstanceOf<OkObjectResult>());
                var file = await db.ReaderFiles.AsNoTracking().SingleAsync();
                Assert.That(await new ReaderPositionController(services.GetRequiredService<MediatR.ISender>(), _currentUser)
                    .Put(active.Id, new PositionUpdate(file.Version, file.PositionVersion, "page:2", .1), default),
                    Is.InstanceOf<OkObjectResult>());
                stale.ReadingFraction = .9;
                Assert.ThrowsAsync<DbUpdateConcurrencyException>(async () => await other.SaveChangesAsync());
            });
        });
    }
    [Test]
    public async Task CreateCompletedBookWithoutFile()
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var controller = new ReaderFileController(services.GetRequiredService<MediatR.ISender>(), _currentUser);
            Assert.That(await controller.CreateCompleted(book.Id, default), Is.InstanceOf<OkObjectResult>());
            db.ChangeTracker.Clear();
            var active = await db.ActiveBooks.SingleAsync();
            Assert.That(active.ReadingFraction, Is.EqualTo(1));
            Assert.That(await db.ReaderFiles.CountAsync(), Is.Zero);
            Assert.That(await controller.CreateCompleted(book.Id, default), Is.InstanceOf<OkObjectResult>());
            Assert.That(await db.ActiveBooks.CountAsync(), Is.EqualTo(1));
            Assert.That(await controller.CreateCompleted(Guid.NewGuid(), default), Is.InstanceOf<NotFoundResult>());
            Assert.That(await controller.Upload(active.Id, Pdf(3), default), Is.InstanceOf<OkObjectResult>());
            db.ChangeTracker.Clear();
            Assert.That((await db.ActiveBooks.SingleAsync()).ReadingFraction, Is.EqualTo(1));
            var otherBook = await DbDataCreator.CreateBookAsync(db, title: "Other book", authorIds: Array.Empty<Guid>(), categoryIds: Array.Empty<Guid>());
            db.ActiveBooks.Add(new ActiveBook(otherBook.Id, _currentUser.Id) { ReadingFraction = 0 });
            await db.SaveChangesAsync();
            Assert.That(await controller.CreateCompleted(otherBook.Id, default), Is.InstanceOf<ConflictObjectResult>());
            db.ChangeTracker.Clear();
            Assert.That((await db.ActiveBooks.SingleAsync(b => b.BookId == otherBook.Id)).ReadingFraction, Is.Zero);
        });
    }

    [Test]
    public async Task CreateBookAndFileIsAtomic()
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var controller = new ReaderFileController(services.GetRequiredService<MediatR.ISender>(), _currentUser);
            var invalid = new FormFile(new MemoryStream(new byte[] { 1 }), 0, 1, "file", "bad.pdf");
            Assert.That(await controller.Create(Guid.NewGuid(), Pdf(1), default), Is.InstanceOf<NotFoundResult>());
            Assert.That(await controller.Create(book.Id, invalid, default), Is.InstanceOf<BadRequestObjectResult>());
            db.ChangeTracker.Clear();
            Assert.That(await db.ActiveBooks.CountAsync(), Is.Zero);
            Assert.That(await db.ReadingEvents.CountAsync(), Is.Zero);
            Assert.That(await controller.Create(book.Id, Pdf(3), default), Is.InstanceOf<OkObjectResult>());
            db.ChangeTracker.Clear();
            Assert.That(await db.ActiveBooks.CountAsync(), Is.EqualTo(1));
            Assert.That(await db.ReaderFiles.CountAsync(), Is.EqualTo(1));
        });
    }
    [Test]
    public async Task ConcurrentCreateAndRetryDoNotDuplicateBooks()
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var pdf = Pdf(3);
            using var buffer = new MemoryStream();
            await pdf.CopyToAsync(buffer);
            var bytes = buffer.ToArray();
            IFormFile Input() => new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", "book.pdf");
            await WithServicesAsync(async (services1, context1) => await WithServicesAsync(async (services2, context2) =>
            {
                var one = new ReaderFileController(services1.GetRequiredService<MediatR.ISender>(), _currentUser);
                var two = new ReaderFileController(services2.GetRequiredService<MediatR.ISender>(), _currentUser);
                var result = await Task.WhenAll(one.Create(book.Id, Input(), default), two.Create(book.Id, Input(), default));
                Assert.That(result, Has.All.InstanceOf<OkObjectResult>());
            }));
            db.ChangeTracker.Clear();
            Assert.That(await db.ActiveBooks.CountAsync(), Is.EqualTo(1));
            Assert.That(await db.ReaderFiles.CountAsync(), Is.EqualTo(1));
            var controller = new ReaderFileController(services.GetRequiredService<MediatR.ISender>(), _currentUser);
            Assert.That(await controller.Create(book.Id, Pdf(4), default), Is.InstanceOf<ConflictObjectResult>());
        });
    }
}
