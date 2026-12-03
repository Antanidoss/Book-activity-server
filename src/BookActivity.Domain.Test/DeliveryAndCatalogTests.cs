using System.Collections.Concurrent;
using System.Diagnostics;
using BookActivity.Common.Test;
using BookActivity.Domain.Constants;
using BookActivity.Domain.Events.ActiveBookEvent;
using BookActivity.Domain.Interfaces.Hubs;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Infrastructure.Data.Outbox;
using HotChocolate.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Bson;
using MongoDB.Driver;
using Moq;
using Newtonsoft.Json.Linq;

namespace BookActivity.Domain.Test;

public class DeliveryAndCatalogTests : BaseTest
{
    protected override void ConfigureServices(IServiceCollection services) =>
        services.Replace(ServiceDescriptor.Singleton(Mock.Of<INotificationsHub>()));

    [Test]
    public async Task FailedStreamWaitsWhileOtherBooksContinue()
    {
        var blockedBook = Guid.NewGuid();
        var otherBook = Guid.NewGuid();
        await WithServicesAsync(async (services, db) =>
        {
            var failed = OutboxMessage.Create(new UpdateActiveBookEvent(blockedBook, 10, 0, _currentUser.Id, Guid.NewGuid()));
            failed.MessageType = "Unknown";
            db.OutboxMessages.Add(failed);
            await db.SaveChangesAsync();
            db.OutboxMessages.Add(OutboxMessage.Create(new RemoveActiveBookEvent(blockedBook, _currentUser.Id)));
            await db.SaveChangesAsync();
            db.OutboxMessages.Add(OutboxMessage.Create(new UpdateActiveBookEvent(otherBook, 20, 0, _currentUser.Id, Guid.NewGuid())));
            await db.SaveChangesAsync();

            var dispatcher = services.GetRequiredService<OutboxDispatcher>();
            Assert.That(await dispatcher.DispatchAsync(), Is.EqualTo(2));
            Assert.That(await db.OutboxMessages.CountAsync(), Is.EqualTo(2));
            var pending = await db.OutboxMessages.OrderBy(m => m.Id).FirstAsync();
            Assert.That(pending.Attempts, Is.EqualTo(1));
            Assert.That(pending.NextAttemptAt, Is.GreaterThan(DateTime.UtcNow));
            Assert.That(await dispatcher.DispatchAsync(), Is.Zero);
            var collection = services.GetRequiredService<IMongoDatabase>().GetCollection<UpdateActiveBookEvent>(EventMessageTypeConstants.UpdateActiveBook);
            Assert.That(await collection.CountDocumentsAsync(e => e.AggregateId == otherBook), Is.EqualTo(1));
            pending.MessageType = nameof(UpdateActiveBookEvent);
            pending.NextAttemptAt = null;
            await db.SaveChangesAsync();
            Assert.That(await dispatcher.DispatchAsync(), Is.EqualTo(2));
            Assert.That(await collection.CountDocumentsAsync(e => e.AggregateId == blockedBook), Is.Zero);
            Assert.That(await db.OutboxMessages.CountAsync(), Is.Zero);
        });
    }

    [Test]
    public async Task ReplayOfAlreadyWrittenMongoEventDoesNotDoubleStatistics()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var pending = OutboxMessage.Create(new UpdateActiveBookEvent(Guid.NewGuid(), 30, 10, _currentUser.Id, Guid.NewGuid()));
            db.OutboxMessages.Add(pending);
            await db.SaveChangesAsync();
            var mongo = services.GetRequiredService<IMongoDatabase>();
            var document = BsonDocument.Parse(pending.Payload);
            document["_id"] = pending.Id;
            // Simulate a crash after Mongo acknowledged the event but before SQL acknowledged delivery.
            await mongo.GetCollection<BsonDocument>(EventMessageTypeConstants.UpdateActiveBook).InsertOneAsync(document);
            await services.GetRequiredService<OutboxDispatcher>().DispatchAsync();
            var events = await mongo.GetCollection<UpdateActiveBookEvent>(EventMessageTypeConstants.UpdateActiveBook).Find(_ => true).ToListAsync();
            Assert.That(events, Has.Count.EqualTo(1));
            Assert.That(events[0].CountPagesRead, Is.EqualTo(20));
        });
    }

    [Test]
    public async Task PercentageProgressSurvivesOutboxDelivery()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var bookId = Guid.NewGuid();
            db.OutboxMessages.Add(OutboxMessage.Create(new UpdateActiveBookEvent(Guid.NewGuid(), .25, _currentUser.Id, bookId)));
            await db.SaveChangesAsync();
            Assert.That(await services.GetRequiredService<OutboxDispatcher>().DispatchAsync(), Is.EqualTo(1));
            var events = await services.GetRequiredService<IMongoDatabase>().GetCollection<UpdateActiveBookEvent>(EventMessageTypeConstants.UpdateActiveBook).Find(e => e.BookId == bookId).ToListAsync();
            Assert.That(events.Single().ProgressDelta, Is.EqualTo(.25).Within(.0001));
        });
    }
    [Test]
    public async Task MigrationPreservesPendingLegacyMessages()
    {
        await WithServicesAsync(async (_, db) =>
        {
            await db.Database.ExecuteSqlRawAsync("""
                DROP TABLE "OutboxMessages";
                CREATE TABLE "OutboxMessages" ("Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    "MessageType" varchar(100) NOT NULL, "Payload" text NOT NULL);
                """);
            var progress = new UpdateActiveBookEvent(Guid.NewGuid(), 10, 0, _currentUser.Id, Guid.NewGuid());
            var message = OutboxMessage.Create(progress);
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"""INSERT INTO "OutboxMessages" ("MessageType", "Payload") VALUES ({message.MessageType}, {message.Payload})""");
            await SchemaMigrations.ApplyAsync((BookActivityContext)db);
            await SchemaMigrations.ApplyAsync((BookActivityContext)db);
            var restored = await db.OutboxMessages.SingleAsync();
            Assert.That(restored.StreamKey, Is.EqualTo(message.StreamKey));
            Assert.That(restored.Payload, Is.EqualTo(message.Payload));
            Assert.That(restored.Attempts, Is.Zero);
        });
    }

    [Test]
    public async Task MigrationDoesNotSilentlyChangeInvalidHistoricalRatings()
    {
        await WithServicesAsync(async (_, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            await db.Database.ExecuteSqlRawAsync("""ALTER TABLE "BookOpinions" DROP CONSTRAINT "CK_BookOpinions_Grade" """);
            db.BookOpinions.Add(new BookOpinion(10, "legacy", _currentUser.Id, book.Id));
            await db.SaveChangesAsync();
            Assert.ThrowsAsync<Npgsql.PostgresException>(() => SchemaMigrations.ApplyAsync((BookActivityContext)db));
            Assert.That((await db.BookOpinions.SingleAsync()).Grade, Is.EqualTo(10));
            Assert.That(await db.Books.AnyAsync(b => b.Id == book.Id), Is.True);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task CatalogUsesBatchedSqlAndWorksWithoutRequestingIds(bool guest)
    {
        await WithServicesAsync(async (services, db) =>
        {
            for (var i = 0; i < 8; i++)
            {
                var book = await DbDataCreator.CreateBookAsync(db, title: $"Book {i}", authorIds: Array.Empty<Guid>(), categoryIds: Array.Empty<Guid>());
                db.BookOpinions.Add(new BookOpinion(4, "review", _currentUser.Id, book.Id));
                db.ActiveBooks.Add(new ActiveBook(100, 0, book.Id, _currentUser.Id));
            }

            await db.SaveChangesAsync();
            if (guest)
                _currentUser = null;
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            using var commands = new SqlCounter(db.Database.GetDbConnection().Database);
            var result = await executor.ExecuteAsync(
                "{ books(take: 10) { items { averageRating bookOpinionsCount isActiveBook hasOpinion } } }");
            using var output = new MemoryStream();
            var writer = System.IO.Pipelines.PipeWriter.Create(output);
            await HotChocolate.Transport.Formatters.JsonResultFormatter.Default.FormatAsync(result, writer, default, default);
            await writer.FlushAsync();
            var json = JObject.Parse(System.Text.Encoding.UTF8.GetString(output.ToArray()));
            await result.DisposeAsync();
            Assert.That(json["errors"], Is.Null, json.ToString());
            var books = (JArray)json["data"]["books"]["items"];
            Assert.That(books, Has.Count.EqualTo(8));
            foreach (var book in books)
            {
                Assert.That((float)book["averageRating"], Is.EqualTo(4));
                Assert.That((int)book["bookOpinionsCount"], Is.EqualTo(1));
                Assert.That((bool)book["isActiveBook"], Is.EqualTo(!guest));
                Assert.That((bool)book["hasOpinion"], Is.EqualTo(!guest));
            }

            Assert.That(commands.Count, Is.InRange(1, 3), "SQL query count must not grow per book/field.");
        });
    }

    private sealed class SqlCounter : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object>>, IDisposable
    {
        private readonly string _database;
        private readonly List<IDisposable> _subscriptions = new();
        private readonly IDisposable _all;
        private int _count;
        public int Count => _count;
        public SqlCounter(string database)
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
                Interlocked.Increment(ref _count);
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
