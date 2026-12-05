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

namespace BookActivity.Domain.Test;

public class ReaderPageCountTests : BaseTest
{
    private static IFormFile Pdf(int pages)
    {
        var builder = new PdfDocumentBuilder();
        for (var i = 0; i < pages; i++)
            builder.AddPage(PageSize.A4);
        var bytes = builder.Build();
        return new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", "book.pdf");
    }

    [Test]
    public async Task UploadUpdatesTotalPagesButRejectsLessThanRead()
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(100, 2, book.Id, _currentUser.Id);
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            var controller = new ReaderFileController(services.GetRequiredService<MediatR.ISender>(), _currentUser);
            Assert.That(await controller.Upload(active.Id, Pdf(3), default), Is.InstanceOf<OkObjectResult>());
            db.ChangeTracker.Clear();
            Assert.That((await db.ActiveBooks.SingleAsync()).TotalNumberPages, Is.EqualTo(3));
            Assert.That((await db.ReaderFiles.SingleAsync()).Position, Is.EqualTo("page:2"));
            Assert.That(await controller.Upload(active.Id, Pdf(4), default, createOnly: true), Is.InstanceOf<ConflictObjectResult>());
            Assert.That(await controller.Upload(active.Id, Pdf(1), default), Is.InstanceOf<ConflictObjectResult>());
            db.ChangeTracker.Clear();
            Assert.That((await db.ActiveBooks.SingleAsync()).TotalNumberPages, Is.EqualTo(3));
            Assert.That(await db.ReaderFiles.CountAsync(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task EpubProgressUsesFractionWithoutCountingPages()
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(null, 0, book.Id, _currentUser.Id);
            var file = new ReaderFile { ActiveBook = active, ActiveBookId = active.Id, Version = Guid.NewGuid(), PositionVersion = Guid.NewGuid(), FileName = "book.epub", Content = new byte[] { 1 } };
            db.ActiveBooks.Add(active);
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();
            var controller = new ReaderPositionController(services.GetRequiredService<MediatR.ISender>(), _currentUser);
            Assert.That(await controller.Put(active.Id, new ReaderPositionController.PositionUpdate(file.Version, file.PositionVersion, "epubcfi(/6/2)", .6), default), Is.InstanceOf<OkObjectResult>());
            db.ChangeTracker.Clear();
            var result = await db.ActiveBooks.SingleAsync();
            Assert.That(result.TotalNumberPages, Is.Null);
            Assert.That(result.ReadingFraction, Is.EqualTo(.6).Within(.0001));
            Assert.That((await db.ReadingEvents.SingleAsync()).ProgressDelta, Is.EqualTo(.6).Within(.0001));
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
                UserId = _currentUser.Id,
                TotalNumberPages = null,
                NumberPagesRead = 0
            };
            var result = await mediator.SendCommandAsync(command, default);
            Assert.That(result.IsValid, Is.True, string.Join(", ", result.Errors));
            Assert.That((await db.ActiveBooks.SingleAsync()).TotalNumberPages, Is.Null);
        });
    }

    [Test]
    public async Task ChangingTotalRejectsConcurrentProgressBasedOnOldTotal()
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(100, 2, book.Id, _currentUser.Id);
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            await WithServicesAsync(async (_, otherContext) =>
            {
                var other = (BookActivityContext)otherContext;
                var stale = await other.ActiveBooks.SingleAsync();
                Assert.That(await new ReaderFileController(services.GetRequiredService<MediatR.ISender>(), _currentUser).Upload(active.Id, Pdf(3), default), Is.InstanceOf<OkObjectResult>());
                stale.NumberPagesRead = 90;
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
            Assert.That(active.TotalNumberPages, Is.Null);
            Assert.That(await db.ReaderFiles.CountAsync(), Is.Zero);
            Assert.That(await controller.CreateCompleted(book.Id, default), Is.InstanceOf<OkObjectResult>());
            Assert.That(await db.ActiveBooks.CountAsync(), Is.EqualTo(1));
            Assert.That(await controller.CreateCompleted(Guid.NewGuid(), default), Is.InstanceOf<NotFoundResult>());
            Assert.That(await controller.Upload(active.Id, Pdf(3), default), Is.InstanceOf<OkObjectResult>());
            db.ChangeTracker.Clear();
            Assert.That((await db.ActiveBooks.SingleAsync()).ReadingFraction, Is.EqualTo(1));
            var otherBook = await DbDataCreator.CreateBookAsync(db, title: "Other book", authorIds: Array.Empty<Guid>(), categoryIds: Array.Empty<Guid>());
            db.ActiveBooks.Add(new ActiveBook(null, 0, otherBook.Id, _currentUser.Id));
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
            Assert.That(await db.OutboxMessages.CountAsync(), Is.Zero);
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
