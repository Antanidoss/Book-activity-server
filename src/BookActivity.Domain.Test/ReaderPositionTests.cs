using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Diagnostics;
using BookActivity.Api.Controllers;
using BookActivity.Common.Test;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MediatR;

namespace BookActivity.Domain.Test;

public class ReaderPositionTests : BaseTest
{
    [Test]
    public async Task PositionReturnsCatalogTitleAndFileNameOnlyToOwner()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db, title: "Спроси маму");
            var active = new ActiveBook(book.Id, _currentUser.Id);
            db.ReaderFiles.Add(new ReaderFile
            {
                ActiveBook = active,
                ActiveBookId = active.Id,
                Version = Guid.NewGuid(),
                PositionVersion = Guid.NewGuid(),
                FileName = "1156-sprosi-mamu.epub",
                Content = [1]
            });
            await db.SaveChangesAsync();

            var sender = services.GetRequiredService<ISender>();
            var owner = new ReaderPositionController(sender, _currentUser);
            var other = new ReaderPositionController(sender, new CurrentUser { Id = Guid.NewGuid() });
            Assert.That(await other.Get(active.Id, default), Is.InstanceOf<NotFoundResult>());
            var response = (OkObjectResult)await owner.Get(active.Id, default);
            Assert.That(response.Value, Has.Property("BookTitle").EqualTo(book.Title));
            Assert.That(response.Value, Has.Property("FileName").EqualTo("1156-sprosi-mamu.epub"));
        });
    }

    [Test, Category("ImportReaderAudit")]
    public async Task AdvancingReadingProgressUpdatesTheActiveBooksModificationTime()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var yesterday = DateTime.UtcNow.Date.AddDays(-1);
            var active = new ActiveBook(book.Id, _currentUser.Id) { TimeOfCreation = yesterday, TimeOfUpdate = yesterday };
            var file = new ReaderFile
            {
                ActiveBook = active,
                ActiveBookId = active.Id,
                Version = Guid.NewGuid(),
                PositionVersion = Guid.NewGuid(),
                FileName = "book.pdf",
                PageCount = 10,
                Content = [1]
            };
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();

            var reader = new ReaderPositionController(services.GetRequiredService<ISender>(), _currentUser);
            var input = new PositionUpdate(file.Version, file.PositionVersion, "page:5", .5, 5);
            Assert.That(await reader.Put(active.Id, input, default), Is.InstanceOf<OkObjectResult>());
            var saved = await db.ActiveBooks.AsNoTracking().SingleAsync(b => b.Id == active.Id);
            Assert.That(saved.ReadingFraction, Is.EqualTo(.5));
            Assert.That(saved.TimeOfCreation, Is.EqualTo(yesterday));
            Assert.That(saved.TimeOfUpdate, Is.GreaterThan(yesterday));
        });
    }

    [TestCase(50)]
    [TestCase(null)]
    public async Task PdfProgressUsesPageRatherThanClientFraction(int? page)
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 10.0 / 100 };
            var file = new ReaderFile { ActiveBook = active, ActiveBookId = active.Id, Version = Guid.NewGuid(), PositionVersion = Guid.NewGuid(), FileName = "book.pdf", PageCount = 100, Content = new byte[] { 1 } };
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();
            var controller = new ReaderPositionController(services.GetRequiredService<ISender>(), _currentUser);
            Assert.That(await controller.Put(active.Id, new PositionUpdate(file.Version, file.PositionVersion, "page:50", .3, page), default), Is.InstanceOf<OkObjectResult>());
            db.ChangeTracker.Clear();
            var saved = await db.ActiveBooks.SingleAsync();
            Assert.That(saved.ReadingFraction, Is.EqualTo(.5).Within(.00001));
            var progress = await db.ReadingEvents.SingleAsync(message => message.ProgressDelta.HasValue);
            Assert.That(progress.ProgressDelta, Is.EqualTo(.4).Within(.00001));
        });
    }

    [TestCase("page:50", 51)]
    [TestCase("page:101", 101)]
    [TestCase("page:0", 0)]
    [TestCase("invalid", 50)]
    public async Task RejectsInvalidPdfPageWithoutChangingPosition(string position, int page)
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 10.0 / 100 };
            var file = new ReaderFile { ActiveBook = active, ActiveBookId = active.Id, Version = Guid.NewGuid(), PositionVersion = Guid.NewGuid(), FileName = "book.pdf", PageCount = 100, Position = "page:10", Content = new byte[] { 1 } };
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();
            var controller = new ReaderPositionController(services.GetRequiredService<ISender>(), _currentUser);
            Assert.That(await controller.Put(active.Id, new PositionUpdate(file.Version, file.PositionVersion, position, .5, page), default), Is.InstanceOf<BadRequestResult>());
            db.ChangeTracker.Clear();
            Assert.That((await db.ReaderFiles.SingleAsync()).Position, Is.EqualTo("page:10"));
            Assert.That(await db.ReadingEvents.CountAsync(), Is.Zero);
        });
    }

    [Test]
    public async Task ReadingProgressIsAvailableInStatisticsWithoutDelivery()
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0 };
            var file = new ReaderFile { ActiveBook = active, ActiveBookId = active.Id, Version = Guid.NewGuid(), PositionVersion = Guid.NewGuid(), FileName = "book.epub", Content = new byte[] { 1 } };
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();
            var controller = new ReaderPositionController(services.GetRequiredService<ISender>(), _currentUser);
            Assert.That(await controller.Put(active.Id, new(file.Version, file.PositionVersion, "position", .4), default), Is.InstanceOf<OkObjectResult>());
            var stats = await services.GetRequiredService<IMediatorHandler>().SendQueryAsync(
                new BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatistic.GetActiveBookStatisticQuery(_currentUser.Id));
            Assert.That(stats.Books.Single().Progress, Is.EqualTo(40).Within(.001));
        });
    }

    [Test]
    public async Task SavesPositionAndProgressAtomicallyAndRejectsStaleOrForeignUpdates()
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 10.0 / 100 };
            var file = new ReaderFile { ActiveBook = active, ActiveBookId = active.Id, Version = Guid.NewGuid(), PositionVersion = Guid.NewGuid(), FileName = "book.pdf", PageCount = 100, Content = new byte[] { 1 } };
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();
            var mediator = services.GetRequiredService<ISender>();
            var controller = new ReaderPositionController(mediator, _currentUser);
            var other = new ReaderPositionController(mediator, new CurrentUser { Id = Guid.NewGuid() });
            var first = new PositionUpdate(file.Version, file.PositionVersion, "page:50", .3, 50);
            Assert.That(await other.Put(active.Id, first, default), Is.InstanceOf<NotFoundResult>());
            Assert.That(await controller.Put(active.Id, first, default), Is.InstanceOf<OkObjectResult>());
            Assert.That((await db.ActiveBooks.AsNoTracking().SingleAsync()).ReadingFraction, Is.EqualTo(.5).Within(.00001));
            Assert.That(await db.ReadingEvents.CountAsync(), Is.EqualTo(1));
            Assert.That(await controller.Put(active.Id, first, default), Is.InstanceOf<ConflictResult>());
            var savedVersion = await db.ReaderFiles.AsNoTracking().Where(f => f.ActiveBookId == active.Id).Select(f => f.PositionVersion).SingleAsync();
            var backwards = new PositionUpdate(file.Version, savedVersion, "page:20", .2);
            Assert.That(await controller.Put(active.Id, backwards, default), Is.InstanceOf<OkObjectResult>());
            Assert.That((await db.ActiveBooks.AsNoTracking().SingleAsync()).ReadingFraction, Is.EqualTo(.5).Within(.00001));
            Assert.That(await db.ReaderFiles.AsNoTracking().Where(f => f.ActiveBookId == active.Id).Select(f => f.Position).SingleAsync(), Is.EqualTo("page:20"));
            Assert.That(await db.ReadingEvents.CountAsync(), Is.EqualTo(1));
        });
    }
    [Test]
    public async Task SavingPositionNeverReadsTheFileContent()
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 10.0 / 100 };
            var file = new ReaderFile { ActiveBook = active, ActiveBookId = active.Id, Version = Guid.NewGuid(), PositionVersion = Guid.NewGuid(), FileName = "book.pdf", PageCount = 100, Content = new byte[] { 1, 2, 3 } };
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();
            var update = new PositionUpdate(file.Version, file.PositionVersion, "page:50", .5, 50);
            db.ChangeTracker.Clear();
            using (var capture = new SqlCapture(db.Database.GetDbConnection().Database))
            {
                await WithServicesAsync(async (otherServices, otherContext) =>
                {
                    var controller = new ReaderPositionController(otherServices.GetRequiredService<ISender>(), _currentUser);
                    Assert.That(await controller.Put(active.Id, update, default), Is.InstanceOf<OkObjectResult>());
                });
                Assert.That(capture.Commands, Is.Not.Empty);
                Assert.That(capture.Commands.Any(sql => sql.Contains("\"Content\"", StringComparison.OrdinalIgnoreCase)), Is.False,
                    "Saving a reading position must not load or update the uploaded file contents.");
            }

            db.ChangeTracker.Clear();
            Assert.That((await db.ReaderFiles.SingleAsync()).Content, Is.EqualTo(new byte[] { 1, 2, 3 }));
        });
    }

    [Test]
    public async Task FailedProgressEventRollsBackPositionAndProgress()
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = .1 };
            var file = new ReaderFile
            {
                ActiveBook = active,
                ActiveBookId = active.Id,
                Version = Guid.NewGuid(),
                PositionVersion = Guid.NewGuid(),
                FileName = "book.pdf",
                PageCount = 100,
                Content = new byte[] { 1 }
            };
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE reading_events ADD CONSTRAINT reject_progress CHECK (\"ProgressDelta\" <= 0)");
            var controller = new ReaderPositionController(services.GetRequiredService<ISender>(), _currentUser);

            Assert.ThrowsAsync<DbUpdateException>(async () => await controller.Put(active.Id,
                new PositionUpdate(file.Version, file.PositionVersion, "page:50", .5), default));
            db.ChangeTracker.Clear();
            Assert.That((await db.ReaderFiles.SingleAsync()).Position, Is.Null);
            Assert.That((await db.ActiveBooks.SingleAsync()).ReadingFraction, Is.EqualTo(.1).Within(.0001));
            Assert.That(await db.ReadingEvents.CountAsync(), Is.Zero);
        });
    }

    [Test]
    public async Task ConcurrentPositionUpdatesSaveExactlyOneVersionAndOneProgressEvent()
    {
        await WithServicesAsync(async (_, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 10.0 / 100 };
            var file = new ReaderFile { ActiveBook = active, ActiveBookId = active.Id, Version = Guid.NewGuid(), PositionVersion = Guid.NewGuid(), FileName = "book.pdf", PageCount = 100, Content = new byte[] { 8, 9 } };
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();
            var first = new PositionUpdate(file.Version, file.PositionVersion, "page:40", .4, 40);
            var second = new PositionUpdate(file.Version, file.PositionVersion, "page:50", .5, 50);
            await WithServicesAsync(async (services1, context1) => await WithServicesAsync(async (services2, context2) =>
            {
                var a = new ReaderPositionController(services1.GetRequiredService<ISender>(), _currentUser);
                var b = new ReaderPositionController(services2.GetRequiredService<ISender>(), _currentUser);
                var outcomes = await Task.WhenAll(a.Put(active.Id, first, default), b.Put(active.Id, second, default));
                Assert.That(outcomes.Count(result => result is OkObjectResult), Is.EqualTo(1));
                Assert.That(outcomes.Count(result => result is ConflictResult), Is.EqualTo(1));
            }));
            db.ChangeTracker.Clear();
            var saved = await db.ReaderFiles.SingleAsync();
            var progress = (await db.ActiveBooks.SingleAsync()).ReadingFraction;
            Assert.That(saved.Position, Is.EqualTo($"page:{progress * 100}"));
            Assert.That(progress, Is.AnyOf(.4, .5));
            Assert.That(saved.Content, Is.EqualTo(new byte[] { 8, 9 }));
            Assert.That(await db.ReadingEvents.CountAsync(), Is.EqualTo(1));
        });
    }
}
