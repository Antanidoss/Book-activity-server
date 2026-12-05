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
    [TestCase(50)]
    [TestCase(null)]
    public async Task PdfProgressUsesPageRatherThanClientFraction(int? page)
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(100, 10, book.Id, _currentUser.Id);
            var file = new ReaderFile { ActiveBook = active, ActiveBookId = active.Id, Version = Guid.NewGuid(), PositionVersion = Guid.NewGuid(), FileName = "book.pdf", Content = new byte[] { 1 } };
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();
            var controller = new ReaderPositionController(services.GetRequiredService<ISender>(), _currentUser);
            Assert.That(await controller.Put(active.Id, new ReaderPositionController.PositionUpdate(file.Version, file.PositionVersion, "page:50", .3, page), default), Is.InstanceOf<OkObjectResult>());
            db.ChangeTracker.Clear();
            var saved = await db.ActiveBooks.SingleAsync();
            Assert.That(saved.NumberPagesRead, Is.EqualTo(50));
            Assert.That(saved.ReadingFraction, Is.EqualTo(.5).Within(.00001));
            var progress = await db.ReadingEvents.SingleAsync(message => message.ProgressDelta.HasValue);
            Assert.That(progress.ProgressDelta, Is.EqualTo(.4).Within(.00001));
        });
    }

    [TestCase("page:50", 51)]
    [TestCase("page:101", 101)]
    [TestCase("invalid", 50)]
    public async Task RejectsInvalidPdfPageWithoutChangingPosition(string position, int page)
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(100, 10, book.Id, _currentUser.Id);
            var file = new ReaderFile { ActiveBook = active, ActiveBookId = active.Id, Version = Guid.NewGuid(), PositionVersion = Guid.NewGuid(), FileName = "book.pdf", Position = "page:10", Content = new byte[] { 1 } };
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();
            var controller = new ReaderPositionController(services.GetRequiredService<ISender>(), _currentUser);
            Assert.That(await controller.Put(active.Id, new ReaderPositionController.PositionUpdate(file.Version, file.PositionVersion, position, .5, page), default), Is.InstanceOf<BadRequestResult>());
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
            var active = new ActiveBook(null, 0, book.Id, _currentUser.Id);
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
            var active = new ActiveBook(100, 10, book.Id, _currentUser.Id);
            var file = new ReaderFile { ActiveBook = active, ActiveBookId = active.Id, Version = Guid.NewGuid(), PositionVersion = Guid.NewGuid(), FileName = "book.pdf", Content = new byte[] { 1 } };
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();
            var mediator = services.GetRequiredService<ISender>();
            var controller = new ReaderPositionController(mediator, _currentUser);
            var other = new ReaderPositionController(mediator, new CurrentUser { Id = Guid.NewGuid() });
            var first = new ReaderPositionController.PositionUpdate(file.Version, file.PositionVersion, "page:50", .3, 50);
            Assert.That(await other.Put(active.Id, first, default), Is.InstanceOf<NotFoundResult>());
            Assert.That(await controller.Put(active.Id, first, default), Is.InstanceOf<OkObjectResult>());
            Assert.That(active.NumberPagesRead, Is.EqualTo(50));
            Assert.That(await db.ReadingEvents.CountAsync(), Is.EqualTo(2));
            Assert.That(await controller.Put(active.Id, first, default), Is.InstanceOf<ConflictResult>());
            var savedVersion = await db.ReaderFiles.AsNoTracking().Where(f => f.ActiveBookId == active.Id).Select(f => f.PositionVersion).SingleAsync();
            var backwards = new ReaderPositionController.PositionUpdate(file.Version, savedVersion, "page:20", .2);
            Assert.That(await controller.Put(active.Id, backwards, default), Is.InstanceOf<OkObjectResult>());
            Assert.That(active.NumberPagesRead, Is.EqualTo(50));
            Assert.That(await db.ReaderFiles.AsNoTracking().Where(f => f.ActiveBookId == active.Id).Select(f => f.Position).SingleAsync(), Is.EqualTo("page:20"));
            Assert.That(await db.ReadingEvents.CountAsync(), Is.EqualTo(2));
        });
    }
    [Test]
    public async Task SavingPositionNeverReadsTheFileContent()
    {
        await WithServicesAsync(async (services, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(100, 10, book.Id, _currentUser.Id);
            var file = new ReaderFile { ActiveBook = active, ActiveBookId = active.Id, Version = Guid.NewGuid(), PositionVersion = Guid.NewGuid(), FileName = "book.pdf", Content = new byte[] { 1, 2, 3 } };
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();
            var update = new ReaderPositionController.PositionUpdate(file.Version, file.PositionVersion, "page:50", .5, 50);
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
    public async Task ConcurrentPositionUpdatesSaveExactlyOneVersionAndOneProgressEvent()
    {
        await WithServicesAsync(async (_, context) =>
        {
            var db = (BookActivityContext)context;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(100, 10, book.Id, _currentUser.Id);
            var file = new ReaderFile { ActiveBook = active, ActiveBookId = active.Id, Version = Guid.NewGuid(), PositionVersion = Guid.NewGuid(), FileName = "book.pdf", Content = new byte[] { 8, 9 } };
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();
            var first = new ReaderPositionController.PositionUpdate(file.Version, file.PositionVersion, "page:40", .4, 40);
            var second = new ReaderPositionController.PositionUpdate(file.Version, file.PositionVersion, "page:50", .5, 50);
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
            var progress = (await db.ActiveBooks.SingleAsync()).NumberPagesRead;
            Assert.That(saved.Position, Is.EqualTo($"page:{progress}"));
            Assert.That(progress, Is.AnyOf(40, 50));
            Assert.That(saved.Content, Is.EqualTo(new byte[] { 8, 9 }));
            Assert.That(await db.ReadingEvents.CountAsync(), Is.EqualTo(2));
        });
    }

    internal sealed class SqlCapture : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object>>, IDisposable
    {
        private readonly string _database;
        private readonly List<IDisposable> _subscriptions = new();
        private readonly IDisposable _all;
        public List<string> Commands { get; } = new();
        public SqlCapture(string database)
        {
            _database = database;
            _all = DiagnosticListener.AllListeners.Subscribe(this);
        }
        public void OnNext(DiagnosticListener listener)
        {
            if (listener.Name == "Microsoft.EntityFrameworkCore")
                _subscriptions.Add(listener.Subscribe(this));
        }
        public void OnNext(KeyValuePair<string, object> value)
        {
            if (value.Value is CommandExecutedEventData data && data.Command.Connection?.Database == _database)
                Commands.Add(data.Command.CommandText);
        }
        public void OnCompleted()
        {
        }
        public void OnError(Exception error)
        {
        }
        public void Dispose()
        {
            _all.Dispose();
            foreach (var subscription in _subscriptions)
                subscription.Dispose();
        }
    }
}
