using BookActivity.Common.Test;
using BookActivity.Domain.Commands.AppUserCommands.SubscribeAppUser;
using BookActivity.Domain.Commands.AppUserCommands.UnsubscribeAppUser;
using BookActivity.Domain.Commands.BookOpinionCommads.AddBookOpinion;
using BookActivity.Domain.Commands.BookOpinionCommads.AddLike;
using BookActivity.Domain.Commands.BookOpinionCommads.AddDislike;
using BookActivity.Domain.Commands.BookOpinionCommads.RemoveLike;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Interfaces.Hubs;
using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;

namespace BookActivity.Domain.Test;

public class AuditFixTests : BaseTest
{
    protected override void ConfigureServices(IServiceCollection services) =>
        services.Replace(ServiceDescriptor.Singleton(Mock.Of<INotificationsHub>()));

    [Test]
    public async Task InvalidRatingDoesNotChangeDatabase()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var result = await services.GetRequiredService<IMediatorHandler>().SendCommandAsync(new AddBookOpinionCommand
            {
                BookId = book.Id,
                UserId = _currentUser.Id,
                Grade = 6,
                Descriptions = "review"
            });
            Assert.That(result.IsValid, Is.False);
            Assert.That(await db.BookOpinions.CountAsync(), Is.Zero);
        });
    }

    [TestCase(0)]
    [TestCase(5)]
    public async Task ReviewBoundaryAndIdenticalRetrySucceed(float grade)
    {
        Guid bookId = default;
        await WithServicesAsync(async (_, db) => bookId = (await DbDataCreator.CreateBookAsync(db)).Id);
        for (var i = 0; i < 2; i++)
            await WithServicesAsync(async (services, db) =>
            {
                var result = await services.GetRequiredService<IMediatorHandler>().SendCommandAsync(new AddBookOpinionCommand
                {
                    BookId = bookId,
                    UserId = _currentUser.Id,
                    Grade = grade,
                    Descriptions = "review"
                });
                Assert.That(result.IsValid, Is.True);
                Assert.That(await db.BookOpinions.CountAsync(), Is.EqualTo(1));
            });
    }

    [Test]
    public async Task SwitchingReactionOnlyChangesSelectedReview()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var other = new AppUser("reviewer", "reviewer@example.com");
            db.Users.Add(other);
            db.BookOpinions.AddRange(new BookOpinion(3, "A", _currentUser.Id, book.Id), new BookOpinion(4, "B", other.Id, book.Id));
            db.BookOpinionDislikes.Add(new BookOpinionDislike(book.Id, _currentUser.Id, _currentUser.Id));
            await db.SaveChangesAsync();
            var result = await services.GetRequiredService<IMediatorHandler>().SendCommandAsync(new AddLikeCommand(_currentUser.Id, book.Id, other.Id));
            Assert.That(result.IsValid, Is.True);
            Assert.That(await db.BookOpinionDislikes.AnyAsync(d => d.UserIdOpinion == _currentUser.Id), Is.True);
            Assert.That(await db.BookOpinionLikes.AnyAsync(l => l.UserIdOpinion == other.Id), Is.True);
        });
    }

    [Test]
    public async Task ConcurrentAndRepeatedReactionsKeepOneRow()
    {
        Guid bookId = default;
        await WithServicesAsync(async (_, db) =>
        {
            bookId = (await DbDataCreator.CreateBookAsync(db)).Id;
            db.BookOpinions.Add(new BookOpinion(4, "review", _currentUser.Id, bookId));
            await db.SaveChangesAsync();
        });
        async Task Like() => await WithServicesAsync(async (services, _) =>
        {
            var result = await services.GetRequiredService<IMediatorHandler>().SendCommandAsync(new AddLikeCommand(_currentUser.Id, bookId, _currentUser.Id));
            Assert.That(result.IsValid, Is.True);
        });
        await Task.WhenAll(Like(), Like());
        await WithServicesAsync(async (services, db) =>
        {
            Assert.That(await db.BookOpinionLikes.CountAsync(), Is.EqualTo(1));
            var bus = services.GetRequiredService<IMediatorHandler>();
            Assert.That((await bus.SendCommandAsync(new AddDislikeCommand(_currentUser.Id, bookId, _currentUser.Id))).IsValid, Is.True);
            Assert.That((await bus.SendCommandAsync(new AddDislikeCommand(_currentUser.Id, bookId, _currentUser.Id))).IsValid, Is.True);
            Assert.That(await db.BookOpinionLikes.CountAsync(), Is.Zero);
            Assert.That(await db.BookOpinionDislikes.CountAsync(), Is.EqualTo(1));
            Assert.That((await bus.SendCommandAsync(new RemoveLikeCommand(_currentUser.Id, bookId, _currentUser.Id))).IsValid, Is.True);
        });
    }

    [Test]
    public async Task ConcurrentSubscriptionsNotifyOnlyOnceAndUnsubscribeIsRepeatable()
    {
        Guid target = default;
        await WithServicesAsync(async (_, db) =>
        {
            var user = new AppUser("target", "target@example.com");
            db.Users.Add(user);
            target = user.Id;
            await db.SaveChangesAsync();
        });
        async Task Subscribe() => await WithServicesAsync(async (services, _) =>
        {
            var result = await services.GetRequiredService<IMediatorHandler>().SendCommandAsync(new SubscribeAppUserCommand(target, _currentUser.Id));
            Assert.That(result.IsValid, Is.True);
        });
        await Task.WhenAll(Subscribe(), Subscribe());
        await WithServicesAsync(async (services, db) =>
        {
            Assert.That(await db.Subscriptions.CountAsync(), Is.EqualTo(1));
            Assert.That(await db.Notifications.CountAsync(), Is.EqualTo(1));
            var bus = services.GetRequiredService<IMediatorHandler>();
            Assert.That((await bus.SendCommandAsync(new UnsubscribeAppUserCommand(target, _currentUser.Id))).IsValid, Is.True);
            Assert.That((await bus.SendCommandAsync(new UnsubscribeAppUserCommand(target, _currentUser.Id))).IsValid, Is.True);
            Assert.That(await db.Subscriptions.CountAsync(), Is.Zero);
        });
    }

    [Test]
    public async Task DatabaseRejectsOutOfRangeRatingEvenWithoutCommand()
    {
        await WithServicesAsync(async (_, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            db.BookOpinions.Add(new BookOpinion(100, "invalid", _currentUser.Id, book.Id));
            Assert.ThrowsAsync<DbUpdateException>(async () => await db.SaveChangesAsync());
        });
    }

    [Test]
    public async Task ReviewForMissingBookReturnsClientError()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var controller = new BookActivity.Api.Controllers.BookOpinionController(
                services.GetRequiredService<BookActivity.Domain.Interfaces.IMediatorHandler>(), _currentUser);
            var result = await controller.AddBookOpinionAsync(new()
            {
                BookId = Guid.NewGuid(),
                Grade = 4,
                Description = "review"
            });
            Assert.That(result, Is.TypeOf<Microsoft.AspNetCore.Mvc.BadRequestObjectResult>());
            Assert.That(((Microsoft.AspNetCore.Mvc.BadRequestObjectResult)result).Value, Does.Contain("Book not found."));
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public async Task RatingWithoutReviewTextIsStoredWithEmptyDescription(string text)
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var result = await services.GetRequiredService<IMediatorHandler>().SendCommandAsync(new AddBookOpinionCommand
            {
                BookId = book.Id,
                UserId = _currentUser.Id,
                Grade = 3,
                Descriptions = text
            });
            Assert.That(result.IsValid, Is.True);
            var review = await db.BookOpinions.AsNoTracking().SingleAsync();
            Assert.That(review.Description, Is.Empty);
            Assert.That(review.Grade, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task SelfAndMissingFollowTargetsAreRejected()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var bus = services.GetRequiredService<IMediatorHandler>();
            Assert.That((await bus.SendCommandAsync(new SubscribeAppUserCommand(_currentUser.Id, _currentUser.Id))).IsValid, Is.False);
            Assert.That((await bus.SendCommandAsync(new SubscribeAppUserCommand(Guid.NewGuid(), _currentUser.Id))).IsValid, Is.False);
            Assert.That(await db.Notifications.CountAsync(), Is.Zero);
        });
    }
}
