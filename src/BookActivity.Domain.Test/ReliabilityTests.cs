using HotChocolate.Execution;
using BookActivity.Common.Test;
using BookActivity.Domain.Commands.ActiveBookCommands;
using BookActivity.Domain.Commands.ActiveBookCommands.AddActiveBook;
using BookActivity.Domain.Commands.ActiveBookCommands.RemoveActiveBook;
using BookActivity.Domain.Constants;
using BookActivity.Domain.Events.ActiveBookEvent;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Interfaces.Hubs;
using BookActivity.Domain.Models;
using BookActivity.Domain.Models.SendNotificationModels;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Infrastructure.Data.Outbox;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Driver;
using Moq;

namespace BookActivity.Domain.Test;

public class ReliabilityTests : BaseTest
{
    private Mock<INotificationsHub> _hub;

    protected override void ConfigureServices(IServiceCollection services)
    {
        _hub = new Mock<INotificationsHub>();
        _hub.Setup(h => h.SendAsync(It.IsAny<NotificationModel>())).Returns(Task.CompletedTask);
        services.Replace(ServiceDescriptor.Singleton(_hub.Object));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task DeletionChecksOwner(bool owner)
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(100, 10, book.Id, _currentUser.Id);
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            var result = await services.GetRequiredService<IRequestHandler<RemoveActiveBookCommand, ValidationResult>>()
                .Handle(new(active.Id, owner ? _currentUser.Id : Guid.NewGuid()), default);
            Assert.That(result.IsValid, Is.EqualTo(owner));
            Assert.That(await db.ActiveBooks.AnyAsync(), Is.EqualTo(!owner));
            Assert.That(await db.OutboxMessages.CountAsync(), Is.EqualTo(owner ? 1 : 0));
        });
    }

    [TestCase(-1, true, false)]
    [TestCase(9, true, false)]
    [TestCase(101, true, false)]
    [TestCase(20, false, false)]
    [TestCase(10, true, true)]
    [TestCase(100, true, true)]
    public async Task ProgressChecksBoundsAndOwner(int pages, bool owner, bool valid)
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(100, 10, book.Id, _currentUser.Id);
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            var result = await services.GetRequiredService<IRequestHandler<UpdateActiveBookCommand, ValidationResult>>()
                .Handle(new() { Id = active.Id, UserId = owner ? _currentUser.Id : Guid.NewGuid(), NumberPagesRead = pages }, default);
            Assert.That(result.IsValid, Is.EqualTo(valid));
            db.ClearChangeTracker();
            Assert.That((await db.ActiveBooks.SingleAsync()).NumberPagesRead, Is.EqualTo(valid ? pages : 10));
            Assert.That(await db.OutboxMessages.CountAsync(), Is.EqualTo(valid && pages != 10 ? 1 : 0));
        });
    }

    [Test]
    public async Task MissingBookReturnsError()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var result = await services.GetRequiredService<IRequestHandler<UpdateActiveBookCommand, ValidationResult>>()
                .Handle(new() { Id = Guid.NewGuid(), UserId = _currentUser.Id, NumberPagesRead = 20 }, default);
            Assert.That(result.IsValid, Is.False);
            Assert.That(await db.OutboxMessages.AnyAsync(), Is.False);
        });
    }

    [Test]
    public async Task StaleUpdateCannotOverwriteProgressOrQueueAnotherEvent()
    {
        await WithServicesAsync(async (staleServices, staleDb) =>
        {
            var book = await DbDataCreator.CreateBookAsync(staleDb);
            var active = new ActiveBook(100, 10, book.Id, _currentUser.Id);
            staleDb.ActiveBooks.Add(active);
            await staleDb.SaveChangesAsync();
            await WithServicesAsync(async (services, db) =>
            {
                var result = await services.GetRequiredService<IRequestHandler<UpdateActiveBookCommand, ValidationResult>>()
                    .Handle(new() { Id = active.Id, UserId = _currentUser.Id, NumberPagesRead = 50 }, default);
                Assert.That(result.IsValid, Is.True);
            });
            var staleResult = await staleServices.GetRequiredService<IRequestHandler<UpdateActiveBookCommand, ValidationResult>>()
                .Handle(new() { Id = active.Id, UserId = _currentUser.Id, NumberPagesRead = 20 }, default);
            Assert.That(staleResult.IsValid, Is.False);
            Assert.That((await staleDb.ActiveBooks.SingleAsync()).NumberPagesRead, Is.EqualTo(50));
            Assert.That(await staleDb.OutboxMessages.CountAsync(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task RolledBackProgressDoesNotReachMongo()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(100, 10, book.Id, _currentUser.Id);
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            await using (var transaction = await db.Database.BeginTransactionAsync())
            {
                var result = await services.GetRequiredService<IRequestHandler<UpdateActiveBookCommand, ValidationResult>>()
                    .Handle(new() { Id = active.Id, UserId = _currentUser.Id, NumberPagesRead = 20 }, default);
                Assert.That(result.IsValid, Is.True);
                await transaction.RollbackAsync();
            }
            db.ClearChangeTracker();
            Assert.That(await db.OutboxMessages.CountAsync(), Is.Zero);
            Assert.That((await db.ActiveBooks.SingleAsync()).NumberPagesRead, Is.EqualTo(10));
            Assert.That(await services.GetRequiredService<IMongoDatabase>().GetCollection<UpdateActiveBookEvent>(
                EventMessageTypeConstants.UpdateActiveBook).CountDocumentsAsync(_ => true), Is.Zero);
        });
    }

    [Test]
    public async Task RetryAfterDeliveryFailureDoesNotDuplicateProgressAndDeleteStaysLast()
    {
        Guid activeId = Guid.NewGuid();
        DateTime timestamp = default;
        await WithServicesAsync(async (services, db) =>
        {
            var progress = new UpdateActiveBookEvent(activeId, 25, 10, _currentUser.Id, Guid.NewGuid());
            timestamp = progress.Timestamp;
            db.OutboxMessages.Add(OutboxMessage.Create(progress));
            await db.SaveChangesAsync();
            var notification = new Notification("hello", _currentUser.Id);
            db.Notifications.Add(notification);
            db.OutboxMessages.Add(OutboxMessage.Create(new NotificationModel(notification.Id, _currentUser.Id, "hello")));
            await db.SaveChangesAsync();
        });
        _hub.Setup(h => h.SendAsync(It.IsAny<NotificationModel>())).ThrowsAsync(new IOException("offline"));
        await WithServicesAsync(async (services, _) =>
            await services.GetRequiredService<OutboxDispatcher>().DispatchAsync());
        _hub.Setup(h => h.SendAsync(It.IsAny<NotificationModel>())).Returns(Task.CompletedTask);
        await WithServicesAsync(async (services, db) =>
        {
            Assert.That(await db.OutboxMessages.CountAsync(), Is.EqualTo(1));
            var pending = await db.OutboxMessages.SingleAsync();
            Assert.That(pending.Attempts, Is.EqualTo(1));
            pending.NextAttemptAt = null;
            await db.SaveChangesAsync();
            await services.GetRequiredService<OutboxDispatcher>().DispatchAsync();
            var collection = services.GetRequiredService<IMongoDatabase>().GetCollection<UpdateActiveBookEvent>(
                EventMessageTypeConstants.UpdateActiveBook);
            var events = await collection.Find(_ => true).ToListAsync();
            Assert.That(events, Has.Count.EqualTo(1));
            Assert.That(events[0].CountPagesRead, Is.EqualTo(15));
            Assert.That(events[0].Timestamp, Is.EqualTo(timestamp).Within(TimeSpan.FromMilliseconds(1)));
            db.OutboxMessages.Add(OutboxMessage.Create(new RemoveActiveBookEvent(activeId, _currentUser.Id)));
            await db.SaveChangesAsync();
            await services.GetRequiredService<OutboxDispatcher>().DispatchAsync();
            Assert.That(await collection.CountDocumentsAsync(_ => true), Is.Zero);
            Assert.That(await db.OutboxMessages.CountAsync(), Is.Zero);
        });
    }

    [Test]
    public async Task NotificationIsStoredBeforeDeliveryAndRollsBackWithCommand()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var follower = new AppUser("reader", "reader@example.com");
            db.Users.Add(follower);
            db.Subscriptions.Add(new Subscription(follower.Id, _currentUser.Id));
            await db.SaveChangesAsync();
            var handler = services.GetRequiredService<IRequestHandler<AddActiveBookCommand, ValidationResult>>();
            await using (var transaction = await db.Database.BeginTransactionAsync())
            {
                await handler.Handle(new() { BookId = book.Id, UserId = _currentUser.Id, TotalNumberPages = 100 }, default);
                Assert.That(await db.Notifications.CountAsync(), Is.EqualTo(1));
                _hub.Verify(h => h.SendAsync(It.IsAny<NotificationModel>()), Times.Never);
                await transaction.RollbackAsync();
            }
            db.ClearChangeTracker();
            Assert.That(await db.Notifications.CountAsync(), Is.Zero);
            Assert.That(await db.OutboxMessages.CountAsync(), Is.Zero);
        });
    }

    [Test]
    public async Task MigrationUpgradesLegacySchemaAndIsRepeatable()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            await db.Database.ExecuteSqlRawAsync("DROP TABLE \"OutboxMessages\"");
            var context = (BookActivityContext)db;
            await SchemaMigrations.ApplyAsync(context);
            await SchemaMigrations.ApplyAsync(context);
            Assert.That(await db.Books.AnyAsync(b => b.Id == book.Id), Is.True);
            db.OutboxMessages.Add(OutboxMessage.Create(new RemoveActiveBookEvent(Guid.NewGuid(), _currentUser.Id)));
            await db.SaveChangesAsync();
            Assert.That(await db.OutboxMessages.CountAsync(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task DatesPreserveHistoricalCreationAndRefreshEveryUpdate()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var historical = DateTime.UtcNow.AddYears(-2);
            book.TimeOfCreation = historical;
            book.TimeOfUpdate = DateTime.UtcNow.AddDays(-1);
            book.Title = "updated";
            var before = DateTime.UtcNow;
            await db.SaveChangesAsync();
            Assert.That(book.TimeOfUpdate, Is.GreaterThanOrEqualTo(before));
            Assert.That(book.TimeOfCreation, Is.EqualTo(historical));
            book.Title = "updated again";
            before = DateTime.UtcNow;
            await db.SaveChangesAsync();
            Assert.That(book.TimeOfUpdate, Is.GreaterThanOrEqualTo(before));
        });
    }

    [TestCase(0, 0, false)]
    [TestCase(-1, 0, false)]
    [TestCase(100, -1, false)]
    [TestCase(100, 101, false)]
    [TestCase(100, 0, true)]
    [TestCase(100, 100, true)]
    public void AddProgressValidation(int total, int read, bool valid)
    {
        var command = new AddActiveBookCommand { BookId = Guid.NewGuid(), UserId = Guid.NewGuid(),
            TotalNumberPages = total, NumberPagesRead = read };
        Assert.That(command.IsValid(), Is.EqualTo(valid));
    }

    [Test]
    public async Task ProfileSummaryPreservesFollowDirectionAndCounts()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var other = new AppUser("other", "other@example.com");
            db.Users.Add(other);
            db.Subscriptions.Add(new Subscription(_currentUser.Id, other.Id));
            await db.SaveChangesAsync();
            var executor = await services.GetRequiredService<HotChocolate.Execution.IRequestExecutorProvider>().GetExecutorAsync();
            var result = await executor.ExecuteAsync(
                "{ users(take: 10) { items { id subscribersCount subscriptionsCount isSubscribed isSubscription activeBookCount bookOpinionCount } } }");
            using var output = new MemoryStream();
            var writer = System.IO.Pipelines.PipeWriter.Create(output);
            await HotChocolate.Transport.Formatters.JsonResultFormatter.Default.FormatAsync(result, writer, default, default);
            await writer.FlushAsync();
            var json = Newtonsoft.Json.Linq.JObject.Parse(System.Text.Encoding.UTF8.GetString(output.ToArray()));
            await result.DisposeAsync();
            Assert.That(json["errors"], Is.Null, json.ToString());
            var users = (Newtonsoft.Json.Linq.JArray)json["data"]["users"]["items"];
            var target = users.Single(u => Guid.Parse((string)u["id"]) == other.Id);
            Assert.That((int)target["subscribersCount"], Is.EqualTo(1));
            Assert.That((int)target["subscriptionsCount"], Is.Zero);
            Assert.That((bool)target["isSubscribed"], Is.True);
            Assert.That((bool)target["isSubscription"], Is.False);
            Assert.That((int)target["activeBookCount"], Is.Zero);
        });
    }

    [Test]
    public async Task FollowListsReturnTheCorrectDirectionAndPage()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var follower = new AppUser("follower", "follower@example.com");
            var followed = new AppUser("followed", "followed@example.com");
            db.Users.AddRange(follower, followed);
            db.Subscriptions.AddRange(new Subscription(follower.Id, _currentUser.Id), new Subscription(_currentUser.Id, followed.Id));
            await db.SaveChangesAsync();
            var executor = await services.GetRequiredService<HotChocolate.Execution.IRequestExecutorProvider>().GetExecutorAsync();
            var result = await executor.ExecuteAsync($"{{ followers: followUsers(userId: \"{_currentUser.Id}\", followers: true, take: 1) {{ items {{ id }} totalCount }} following: followUsers(userId: \"{_currentUser.Id}\", followers: false, take: 1) {{ items {{ id }} totalCount }} empty: followUsers(userId: \"{_currentUser.Id}\", followers: true, skip: 1, take: 1) {{ items {{ id }} totalCount }} }}");
            using var output = new MemoryStream();
            var writer = System.IO.Pipelines.PipeWriter.Create(output);
            await HotChocolate.Transport.Formatters.JsonResultFormatter.Default.FormatAsync(result, writer, default, default);
            await writer.FlushAsync();
            var json = Newtonsoft.Json.Linq.JObject.Parse(System.Text.Encoding.UTF8.GetString(output.ToArray()));
            await result.DisposeAsync();
            Assert.That(json["errors"], Is.Null, json.ToString());
            Assert.That((string)json["data"]["followers"]["items"][0]["id"], Is.EqualTo(follower.Id.ToString()));
            Assert.That((string)json["data"]["following"]["items"][0]["id"], Is.EqualTo(followed.Id.ToString()));
            Assert.That((int)json["data"]["empty"]["totalCount"], Is.EqualTo(1));
            Assert.That(json["data"]["empty"]["items"], Is.Empty);
        });
    }

    [Test]
    public async Task DailyStatisticsCombineUpdatesAndHandleMissingBooks()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var missingBookId = Guid.NewGuid();
            var events = services.GetRequiredService<IMongoDatabase>()
                .GetCollection<UpdateActiveBookEvent>(EventMessageTypeConstants.UpdateActiveBook);
            await events.InsertManyAsync(new[]
            {
                new UpdateActiveBookEvent(Guid.NewGuid(), 20, 10, _currentUser.Id, book.Id),
                new UpdateActiveBookEvent(Guid.NewGuid(), 35, 20, _currentUser.Id, book.Id),
                new UpdateActiveBookEvent(Guid.NewGuid(), 7, 0, _currentUser.Id, missingBookId)
            });
            var query = new BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatisticByDay.GetActiveBooksStatisticByDayQuery(DateTime.UtcNow.Date, _currentUser.Id);
            var result = (await services.GetRequiredService<IMediatorHandler>().SendQueryAsync(query)).ToArray();
            Assert.That(result, Has.Length.EqualTo(2));
            Assert.That(result.Single(r => r.BookId == book.Id).CountPagesRead, Is.EqualTo(25));
            Assert.That(result.Single(r => r.BookId == null).CountPagesRead, Is.EqualTo(7));
        });
    }

    [Test]
    public void DayFilterExcludesOtherDaysInTheSameYear()
    {
        var day = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc);
        var filter = new BookActivity.Domain.Specifications.EventSpecs.EventByDateCreateSpec<UpdateActiveBookEvent>(day)
            .ToExpression().Compile();
        foreach (var offset in new[] { -1, 0, 86399999, 86400000 })
        {
            var payload = MongoDB.Bson.BsonDocument.Parse(OutboxMessage.Create(
                new UpdateActiveBookEvent(Guid.NewGuid(), 10, 0, _currentUser.Id, Guid.NewGuid())).Payload);
            payload["Timestamp"] = new MongoDB.Bson.BsonDateTime(day.AddMilliseconds(offset));
            var progress = MongoDB.Bson.Serialization.BsonSerializer.Deserialize<UpdateActiveBookEvent>(payload);
            Assert.That(filter(progress), Is.EqualTo(offset >= 0 && offset < 86400000));
        }
    }

    [Test]
    public async Task ActiveBookControllerKeepsResponseAndUsesAuthenticatedUser()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var controller = new BookActivity.Api.Controllers.ActiveBookController(services.GetRequiredService<IMediatorHandler>(), _currentUser);
            var added = await controller.AddActiveBookAsync(new()
            {
                BookId = book.Id, UserId = Guid.NewGuid(), TotalNumberPages = 100
            });
            Assert.That(added.Success, Is.True);
            Assert.That((await db.ActiveBooks.SingleAsync()).UserId, Is.EqualTo(_currentUser.Id));
            var updated = await controller.UpdateNumberPagesReadAsync(new() { ActiveBookId = added.Result, NumberPagesRead = 30, UserId = Guid.NewGuid() });
            Assert.That(updated, Is.TypeOf<Microsoft.AspNetCore.Mvc.OkResult>());
            Assert.That((await db.ActiveBooks.SingleAsync()).NumberPagesRead, Is.EqualTo(30));
            var removed = await controller.RemoveActiveBookAsync(added.Result);
            Assert.That(removed, Is.TypeOf<Microsoft.AspNetCore.Mvc.OkResult>());
            Assert.That(await db.ActiveBooks.AnyAsync(), Is.False);
        });
    }
}
