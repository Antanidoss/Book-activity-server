using BookActivity.Common.Test;
using BookActivity.Domain.Commands.ActiveBookCommands.RemoveActiveBook;
using BookActivity.Domain.Commands.ReaderFiles;
using BookActivity.Domain.Diary;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BookActivity.Domain.Test;

public class DiarySessionCacheTests : BaseTest
{
    private DateTimeOffset _now;

    protected override void ConfigureServices(IServiceCollection services)
    {
        _now = DateTimeOffset.UtcNow;
        var clock = new Mock<TimeProvider>();
        clock.Setup(c => c.GetUtcNow()).Returns(() => _now);
        services.AddSingleton(clock.Object);
    }

    private async Task<ReadingSession> AddSessionAsync(IDbContext db, DateTime end)
    {
        var book = await DbDataCreator.CreateBookAsync(db);
        var active = new ActiveBook(book.Id, _currentUser.Id) { PaperPageCount = 100 };
        db.ActiveBooks.Add(active);
        var session = new ReadingSession
        {
            UserId = _currentUser.Id,
            ActiveBookId = active.Id,
            ReadingNumber = 1,
            StartedAt = end.AddHours(-1),
            FinishedAt = end,
            DurationSeconds = 3600,
            PageCount = 100,
            EndProgress = .25
        };
        db.ReadingSessions.Add(session);
        await db.SaveChangesAsync();
        return session;
    }

    [Test]
    public Task PageUpdateReusesSessionTotalsUntilTheBookIsRemoved() =>
        WithServicesAsync(async (services, db) =>
        {
            var user = _currentUser.Id;
            var sender = services.GetRequiredService<ISender>();
            var session = await AddSessionAsync(db, _now.UtcDateTime);
            var summary = new GetDiary(user, []);
            Assert.That((await sender.Send(summary)).PagesPerHour, Is.EqualTo(25));
            await sender.Send(new UpdatePaperPage(session.ActiveBookId, user, 35, null));
            using (var sql = new SqlCapture(db.Database.GetDbConnection().Database))
            {
                using var scope = services.CreateScope();
                var diary = await scope.ServiceProvider.GetRequiredService<ISender>().Send(new GetDiary(user));
                Assert.That(diary.Pages, Is.EqualTo(35));
                Assert.That(diary.PagesPerHour, Is.EqualTo(25));
                Assert.That(diary.BooksPerHour, Is.EqualTo(.25));
                Assert.That(diary.Entries.Single().History.Single().Seconds, Is.EqualTo(3600));
                Assert.That(string.Join('\n', sql.Commands), Does.Contain("reading_events")
                    .And.Not.Contain("reading_sessions"));
            }

            db.ClearChangeTracker();
            await sender.Send(new RemoveActiveBookCommand(session.ActiveBookId, user));
            var removed = await sender.Send(summary);
            Assert.That(removed.TotalSeconds, Is.Zero);
            Assert.That(removed.SessionCount, Is.Zero);
            Assert.That(removed.PagesPerHour, Is.Null);
        });

    [Test]
    public Task DeletingSessionInvalidatesCachedTotalsOnlyAfterCommit() =>
        WithServicesAsync(async (services, db) =>
        {
            var session = await AddSessionAsync(db, _now.UtcDateTime);
            var sender = services.GetRequiredService<ISender>();
            var diary = new GetDiary(_currentUser.Id, []);
            Assert.That((await sender.Send(diary)).SessionCount, Is.EqualTo(1));
            await using (var transaction = await db.Database.BeginTransactionAsync())
            {
                db.ReadingSessions.Remove(session);
                await db.SaveChangesAsync();
                await transaction.RollbackAsync();
            }

            using (var sql = new SqlCapture(db.Database.GetDbConnection().Database))
            {
                using var scope = services.CreateScope();
                var result = await scope.ServiceProvider.GetRequiredService<ISender>().Send(diary);
                Assert.That(result.SessionCount, Is.EqualTo(1));
                Assert.That(sql.Commands, Is.Empty);
            }

            db.ReadingSessions.Remove(session);
            await db.SaveChangesAsync();
            Assert.That((await sender.Send(diary)).SessionCount, Is.Zero);
        });

    [Test]
    public Task MinutesFollowLocalMidnightAndZoneChangesEvenWhenTheDateStaysTheSame() =>
        WithServicesAsync(async (services, db) =>
        {
            _now = new DateTimeOffset(2025, 1, 1, 22, 59, 59, TimeSpan.Zero);
            var user = _currentUser.Id;
            var sender = services.GetRequiredService<ISender>();
            await AddSessionAsync(db, _now.UtcDateTime.Date.AddMinutes(-10));

            var diary = new GetDiary(user, []);
            Assert.That((await sender.Send(diary)).Minutes, Is.Zero);
            await sender.Send(new SaveReadingTimeZone(user, "Europe/Berlin"));
            Assert.That((await sender.Send(diary)).Minutes, Is.EqualTo(60));
            _now = _now.AddSeconds(1);
            var tomorrow = await sender.Send(diary);
            Assert.That(tomorrow.Today, Is.EqualTo(new DateOnly(2025, 1, 2)));
            Assert.That(tomorrow.Minutes, Is.Zero);
            Assert.That(tomorrow.TotalSeconds, Is.EqualTo(3600));
        });
}
