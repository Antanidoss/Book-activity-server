using BookActivity.Common.Test;
using BookActivity.Domain.Constants;
using BookActivity.Domain.Events.ActiveBookEvent;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatistic;
using BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatisticByDay;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;

namespace BookActivity.Domain.Test;

public class ReadingProgressStatisticTests : BaseTest
{
    [Test]
    public async Task PagesPerWeekUsesIsoWeekAndYear()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var events = services.GetRequiredService<IMongoDatabase>().GetCollection<UpdateActiveBookEvent>(EventMessageTypeConstants.UpdateActiveBook);
            var first = new UpdateActiveBookEvent(Guid.NewGuid(), 10, 0, _currentUser.Id, book.Id);
            var second = new UpdateActiveBookEvent(Guid.NewGuid(), 20, 0, _currentUser.Id, book.Id);
            typeof(BookActivity.Domain.Core.Event).GetProperty(nameof(first.Timestamp))!.SetValue(first, new DateTime(2025, 1, 10, 0, 0, 0, DateTimeKind.Utc));
            typeof(BookActivity.Domain.Core.Event).GetProperty(nameof(second.Timestamp))!.SetValue(second, new DateTime(2026, 1, 9, 0, 0, 0, DateTimeKind.Utc));
            await events.InsertManyAsync(new[] { first, second });

            var stats = await services.GetRequiredService<IMediatorHandler>().SendQueryAsync(new GetActiveBookStatisticQuery(_currentUser.Id));

            Assert.That(stats.AveragePagesReadPerWeek, Is.EqualTo(15));
        });
    }

    [Test]
    public async Task PagesPerYearIncludesOnlyLast364UtcDays()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var events = services.GetRequiredService<IMongoDatabase>().GetCollection<UpdateActiveBookEvent>(EventMessageTypeConstants.UpdateActiveBook);
            var dates = new[] { DateTime.UtcNow.Date.AddDays(-364), DateTime.UtcNow.Date.AddDays(-363), DateTime.UtcNow.Date, DateTime.UtcNow.Date.AddDays(1) };
            var entries = dates.Select((date, index) =>
            {
                var entry = new UpdateActiveBookEvent(Guid.NewGuid(), index == 3 ? 80 : (index + 1) * 10, 0, _currentUser.Id, book.Id);
                typeof(BookActivity.Domain.Core.Event).GetProperty(nameof(entry.Timestamp))!.SetValue(entry, date);
                return entry;
            }).ToArray();
            await events.InsertManyAsync(entries);

            var stats = await services.GetRequiredService<IMediatorHandler>().SendQueryAsync(new GetActiveBookStatisticQuery(_currentUser.Id));

            Assert.That(stats.NumberPagesReadPerYear, Is.EqualTo(50));
        });
    }

    [Test]
    public async Task ReportsPercentagePointsAndIgnoresHistoricalPageCounts()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var events = services.GetRequiredService<IMongoDatabase>().GetCollection<UpdateActiveBookEvent>(EventMessageTypeConstants.UpdateActiveBook);
            await events.InsertManyAsync(new[] {
                new UpdateActiveBookEvent(Guid.NewGuid(), .1, _currentUser.Id, book.Id),
                new UpdateActiveBookEvent(Guid.NewGuid(), .2, _currentUser.Id, book.Id),
                new UpdateActiveBookEvent(Guid.NewGuid(), 90, 20, _currentUser.Id, book.Id)
            });
            var mediator = services.GetRequiredService<IMediatorHandler>();
            var stats = await mediator.SendQueryAsync(new GetActiveBookStatisticQuery(_currentUser.Id));
            Assert.That(stats.AverageProgressPerDay, Is.EqualTo(30).Within(.001));
            Assert.That(stats.ProgressPerYear, Is.EqualTo(30).Within(.001));
            Assert.That(stats.ReadingProgressCalendar.Single().Progress, Is.EqualTo(30).Within(.001));
            var day = await mediator.SendQueryAsync(new GetActiveBooksStatisticByDayQuery(DateTime.UtcNow.Date, _currentUser.Id));
            Assert.That(day.Single().Progress, Is.EqualTo(30).Within(.001));
        });
    }

    [Test]
    public async Task AggregatesBookProgress()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            db.ActiveBooks.Add(new BookActivity.Domain.Models.ActiveBook(100, 100, book.Id, _currentUser.Id));
            await db.SaveChangesAsync();
            var events = services.GetRequiredService<IMongoDatabase>().GetCollection<UpdateActiveBookEvent>(EventMessageTypeConstants.UpdateActiveBook);
            await events.InsertOneAsync(new UpdateActiveBookEvent(Guid.NewGuid(), .25, _currentUser.Id, book.Id));
            var stats = await services.GetRequiredService<IMediatorHandler>().SendQueryAsync(new GetActiveBookStatisticQuery(_currentUser.Id));
            Assert.That(stats.Books.Single(x => x.BookId == book.Id).Progress, Is.EqualTo(25).Within(.001));
            Assert.That(stats.Books.Single(x => x.BookId == book.Id).ReadingPercentage, Is.EqualTo(100));
            Assert.That(stats.Books.Single(x => x.BookId == book.Id).DailyProgress.Single().Progress, Is.EqualTo(25).Within(.001));
        });
    }

    [Test]
    public async Task IncludesBookWithoutReadingEvents()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            db.ActiveBooks.Add(new BookActivity.Domain.Models.ActiveBook(100, 0, book.Id, _currentUser.Id));
            await db.SaveChangesAsync();
            var stats = await services.GetRequiredService<IMediatorHandler>().SendQueryAsync(new GetActiveBookStatisticQuery(_currentUser.Id));
            Assert.That(stats.Books.Single(x => x.BookId == book.Id).Progress, Is.Zero);
        });
    }
}
