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
}
