using BookActivity.Common.Test;
using BookActivity.Domain.Constants;
using BookActivity.Domain.Events.ActiveBookEvent;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatistic;
using BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatisticByDay;
using Microsoft.Extensions.DependencyInjection;
using BookActivity.Domain.Models;

namespace BookActivity.Domain.Test;

public class ReadingProgressStatisticTests : BaseTest
{
    [Test, Category("BackendLogicAudit")]
    public async Task RemovingBookInvalidatesDayStatisticsRequestedWithTime()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id);
            db.ActiveBooks.Add(active);
            var day = new DateTime(2026, 5, 11, 0, 0, 0, DateTimeKind.Utc);
            db.ReadingEvents.Add(new ReadingEvent
            {
                BookId = book.Id,
                ActiveBookId = active.Id,
                UserId = _currentUser.Id,
                Timestamp = day.AddHours(10),
                ProgressDelta = .25
            });
            await db.SaveChangesAsync();

            var mediator = services.GetRequiredService<IMediatorHandler>();
            var query = new GetActiveBooksStatisticByDayQuery(day.AddHours(12), _currentUser.Id);
            Assert.That((await mediator.SendQueryAsync(query)).Single().Progress, Is.EqualTo(25));
            var removal = await mediator.SendCommandAsync(
                new BookActivity.Domain.Commands.ActiveBookCommands.RemoveActiveBook.RemoveActiveBookCommand(
                    active.Id, _currentUser.Id));
            Assert.That(removal.IsValid, Is.True);
            Assert.That(await mediator.SendQueryAsync(new GetActiveBooksStatisticByDayQuery(day, _currentUser.Id)), Is.Empty);
            Assert.That(await mediator.SendQueryAsync(query), Is.Empty);
        });
    }

    [Test]
    public async Task ProgressPerWeekUsesIsoWeekAndYear()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            var first = new UpdateActiveBookEvent(active.Id, .1, _currentUser.Id, book.Id);
            var second = new UpdateActiveBookEvent(active.Id, .2, _currentUser.Id, book.Id);
            typeof(BookActivity.Domain.Core.Event).GetProperty(nameof(first.Timestamp))!.SetValue(first, new DateTime(2025, 1, 10, 0, 0, 0, DateTimeKind.Utc));
            typeof(BookActivity.Domain.Core.Event).GetProperty(nameof(second.Timestamp))!.SetValue(second, new DateTime(2026, 1, 9, 0, 0, 0, DateTimeKind.Utc));
            db.ReadingEvents.AddRange(new ReadingEvent(first), new ReadingEvent(second));
            await db.SaveChangesAsync();

            var stats = await services.GetRequiredService<IMediatorHandler>().SendQueryAsync(new GetActiveBookStatisticQuery(_currentUser.Id));

            Assert.That(stats.AverageProgressPerWeek, Is.EqualTo(15));
        });
    }

    [Test]
    public async Task ProgressPerYearIncludesOnlyLast364UtcDays()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            var dates = new[] { DateTime.UtcNow.Date.AddDays(-364), DateTime.UtcNow.Date.AddDays(-363), DateTime.UtcNow.Date, DateTime.UtcNow.Date.AddDays(1) };
            var entries = dates.Select((date, index) =>
            {
                var entry = new UpdateActiveBookEvent(active.Id, index == 3 ? .8 : (index + 1) * .1, _currentUser.Id, book.Id);
                typeof(BookActivity.Domain.Core.Event).GetProperty(nameof(entry.Timestamp))!.SetValue(entry, date);
                return entry;
            }).ToArray();
            db.ReadingEvents.AddRange(entries.Select(entry => new ReadingEvent(entry)));
            await db.SaveChangesAsync();

            var stats = await services.GetRequiredService<IMediatorHandler>().SendQueryAsync(new GetActiveBookStatisticQuery(_currentUser.Id));

            Assert.That(stats.ProgressPerYear, Is.EqualTo(50));
        });
    }

    [Test]
    public async Task ReportsPercentagePoints()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.0 / 100 };
            db.ActiveBooks.Add(active);
            db.ReadingEvents.AddRange(new[] {
                new ReadingEvent(new UpdateActiveBookEvent(active.Id, .1, _currentUser.Id, book.Id)),
                new ReadingEvent(new UpdateActiveBookEvent(active.Id, .2, _currentUser.Id, book.Id))
            });
            await db.SaveChangesAsync();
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
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 100.0 / 100 };
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            db.ReadingEvents.Add(new ReadingEvent(new UpdateActiveBookEvent(active.Id, .25, _currentUser.Id, book.Id)));
            await db.SaveChangesAsync();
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
            db.ActiveBooks.Add(new BookActivity.Domain.Models.ActiveBook(book.Id, _currentUser.Id));
            await db.SaveChangesAsync();
            var stats = await services.GetRequiredService<IMediatorHandler>().SendQueryAsync(new GetActiveBookStatisticQuery(_currentUser.Id));
            Assert.That(stats.Books.Single(x => x.BookId == book.Id).Progress, Is.Zero);
        });
    }
}
