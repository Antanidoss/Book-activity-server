using BookActivity.Api.Controllers;
using BookActivity.Common.Test;
using BookActivity.Domain.Achievements;
using BookActivity.Domain.Commands.ReaderFiles;
using BookActivity.Domain.Commands.ReadingTimers;
using BookActivity.Domain.Diary;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BookActivity.Domain.Test;

public class ReadingTimerTests : BaseTest
{
    private DateTimeOffset now;

    protected override void ConfigureServices(IServiceCollection services)
    {
        now = DateTimeOffset.UtcNow;
        var clock = new Mock<TimeProvider>();
        clock.Setup(c => c.GetUtcNow()).Returns(() => now);
        services.AddSingleton(clock.Object);
    }

    [Test]
    public async Task CompletingAllGoalsInOneSessionRecordsEachPeriodOnceAndKeepsTheBadgeAfterBreaks()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var sender = services.GetRequiredService<ISender>();
            var timer = new ReadingTimerController(sender, _currentUser);
            var user = _currentUser.Id;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = await sender.Send(new CreatePaperBook(book.Id, user, 100, 0));
            var goals = new GoalsInput(null, 2, 1, 1, "Europe/Minsk");
            await sender.Send(new SaveGoals(user, goals));
            var today = (await sender.Send(new GetDiary(user))).Today;
            var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
            now = new DateTimeOffset(today.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc));
            db.GoalCompletions.AddRange(Enumerable.Range(1, 6).Select(offset => new GoalCompletion
            {
                UserId = user,
                Kind = GoalCompletion.Minutes,
                PeriodStart = today.AddDays(-2 * offset),
                Target = 5
            }));
            await db.SaveChangesAsync();

            var session = Read(await timer.Start(active.ActiveBookId, default));
            now = now.AddMinutes(2);
            Read(await timer.Finish(session.Id, session.Version, default, 100, session.BookUpdatedAt));
            var profile = await sender.Send(new GetAchievements(user));
            Assert.That(profile.EarnedIds, Does.Contain("daily-goal-7"));
            Assert.That(profile.EarnedIds, Does.Not.Contain("streak-3"));
            Assert.That(profile.EarnedIds, Does.Not.Contain("daily-goal-30"));

            await sender.Send(new SaveGoals(user, goals with
            {
                Minutes = 1
            }));
            await sender.Send(new SaveGoals(user, new GoalsInput(null, null, null, null)));
            var diary = await sender.Send(new GetDiary(user));
            Assert.That(diary.GoalHistory, Has.Count.EqualTo(9));
            Assert.That(diary.GoalHistory, Does.Contain(new CompletedGoal("minutes", today, 2)));
            Assert.That(diary.GoalHistory, Does.Contain(new CompletedGoal("days", monday, 1)));
            Assert.That(diary.GoalHistory, Does.Contain(new CompletedGoal("books", new DateOnly(today.Year, 1, 1), 1)));
            Assert.That(diary.GoalHistory.Select(h => h.PeriodStart), Is.Ordered.Descending);
            Assert.That((await sender.Send(new GetDiary(Guid.NewGuid()))).GoalHistory, Is.Empty);
            var featured = await sender.Send(new SetFeaturedAchievements(user, ["daily-goal-7"]));
            Assert.That(featured.FeaturedIds, Is.EqualTo(new[] { "daily-goal-7" }));
        });
    }

    [Test]
    public async Task RestoresOneOwnedSessionAndExcludesPausesFromSavedDigitalProgress()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var sender = services.GetRequiredService<ISender>();
            var timer = new ReadingTimerController(sender, _currentUser);
            var other = new ReadingTimerController(sender, new CurrentUser { Id = Guid.NewGuid() });
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = .1, ReadingNumber = 2 };
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            Assert.That(await other.Start(active.Id, default), Is.TypeOf<NotFoundObjectResult>());
            var session = Read(await timer.Start(active.Id, default));
            Assert.That(await timer.Start(active.Id, default), Is.TypeOf<ConflictObjectResult>());
            Assert.That(await other.Current(default), Is.TypeOf<NoContentResult>());
            Assert.That(await other.Cancel(session.Id, session.Version, default), Is.TypeOf<ConflictObjectResult>());

            now = now.AddSeconds(30);
            var paused = Read(await timer.Pause(session.Id, session.Version, default));
            db.ClearChangeTracker();
            now = now.AddMinutes(4);
            var restored = Read(await timer.Current(default));
            Assert.That(restored.Paused, Is.True);
            Assert.That(restored.ElapsedSeconds, Is.EqualTo(30));
            var resumed = Read(await timer.Resume(session.Id, paused.Version, default));
            Assert.That(await timer.Finish(session.Id, paused.Version, default), Is.TypeOf<ConflictObjectResult>());

            now = now.AddSeconds(15);
            await db.ActiveBooks.ExecuteUpdateAsync(set => set.SetProperty(b => b.ReadingFraction, .25));
            var finished = Read(await timer.Finish(session.Id, resumed.Version, default));
            Assert.That(finished.ElapsedSeconds, Is.EqualTo(45));
            Assert.That(finished.Progress, Is.EqualTo(.25));
            Assert.That(await timer.Current(default), Is.TypeOf<NoContentResult>());
            var saved = await db.ReadingSessions.AsNoTracking().SingleAsync();
            Assert.That(saved.ReadingNumber, Is.EqualTo(2));
            Assert.That(saved.StartProgress, Is.EqualTo(.1));
            Assert.That(saved.EndProgress, Is.EqualTo(.25));
            Assert.That(saved.DurationSeconds, Is.EqualTo(45));
            Assert.That(await db.ReadingEvents.AnyAsync(), Is.False);
            var next = Read(await timer.Start(active.Id, default));
            Assert.That(await timer.Cancel(next.Id, next.Version, default), Is.TypeOf<NoContentResult>());
            Assert.That(await db.ReadingSessions.CountAsync(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task ReaderCheckpointsCountOnlyVisibleTimeOnceAcrossTabsAndPreserveManualTimers()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var sender = services.GetRequiredService<ISender>();
            var timer = new ReadingTimerController(sender, _currentUser);
            var other = new ReadingTimerController(sender, new CurrentUser { Id = Guid.NewGuid() });
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = .1, ReadingNumber = 2 };
            var file = new ReaderFile
            {
                ActiveBook = active,
                ActiveBookId = active.Id,
                Version = Guid.NewGuid(),
                FileName = "book.pdf",
                Content = [1],
                PageCount = 100
            };
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();

            var id = Guid.NewGuid();
            await sender.Send(new SaveGoals(_currentUser.Id, new GoalsInput(null, 1, null, null, "UTC")));
            Task<IActionResult> Save(Guid session, int seconds) =>
                timer.Activity(active.Id, file.Version, 2, session, seconds, default);

            Assert.That(await other.Activity(active.Id, file.Version, 2, id, 0, default),
                Is.TypeOf<NotFoundObjectResult>());
            Assert.That(await timer.Activity(active.Id, file.Version, 1, id, 0, default),
                Is.TypeOf<ConflictObjectResult>());
            Assert.That(await timer.Activity(active.Id, Guid.NewGuid(), 2, id, 0, default),
                Is.TypeOf<ConflictObjectResult>());
            Assert.That(await Save(id, -1), Is.TypeOf<BadRequestObjectResult>());
            Assert.That(await Save(id, 0), Is.TypeOf<NoContentResult>());
            Assert.That((await sender.Send(new GetDiary(_currentUser.Id))).SessionCount, Is.Zero);
            now = now.AddSeconds(30);
            await db.ActiveBooks.ExecuteUpdateAsync(set => set.SetProperty(b => b.ReadingFraction, .2));
            await Save(id, 30);
            await Save(id, 30);
            Assert.That(await db.GoalCompletions.CountAsync(), Is.Zero);
            var secondTab = Guid.NewGuid();
            await Save(secondTab, 0);
            now = now.AddSeconds(30);
            await Save(id, 60);
            await Save(secondTab, 30);
            await Save(id, 30);

            var summary = await sender.Send(new GetDiary(_currentUser.Id));
            Assert.That(summary.TotalSeconds, Is.EqualTo(60));
            Assert.That(summary.GoalHistory.Single(), Is.EqualTo(
                new CompletedGoal("minutes", DateOnly.FromDateTime(now.UtcDateTime), 1)));
            Assert.That(summary.SessionCount, Is.EqualTo(1));
            Assert.That(summary.PagesPerHour, Is.EqualTo(600).Within(.01));
            Assert.That(await timer.Current(default), Is.TypeOf<NoContentResult>());
            now = now.AddHours(1);
            var resumed = Guid.NewGuid();
            await Save(resumed, 0);
            now = now.AddSeconds(15);
            await Save(resumed, 15);
            var manual = Read(await timer.Start(active.Id, default));
            now = now.AddSeconds(30);
            Assert.That(await Save(resumed, 45), Is.TypeOf<ConflictObjectResult>());
            Assert.That(Read(await timer.Current(default)).Id, Is.EqualTo(manual.Id));
            Assert.That((await sender.Send(new GetDiary(_currentUser.Id))).TotalSeconds, Is.EqualTo(75));
        });
    }

    [Test]
    public async Task ADelayedCheckpointAfterMidnightCreditsOnlyNewSeconds()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var sender = services.GetRequiredService<ISender>();
            var timer = new ReadingTimerController(sender, _currentUser);
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id);
            var file = new ReaderFile
            {
                ActiveBook = active,
                ActiveBookId = active.Id,
                Version = Guid.NewGuid(),
                FileName = "book.pdf",
                Content = [1],
                PageCount = 100
            };
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();

            var user = _currentUser.Id;
            await sender.Send(new SaveGoals(user, new GoalsInput(null, 5, null, null, "UTC")));
            var id = Guid.NewGuid();
            var midnight = DateTimeOffset.UtcNow.Date;
            async Task Save(int seconds)
            {
                now = new DateTimeOffset(midnight, TimeSpan.Zero).AddSeconds(seconds - 360);
                Assert.That(await timer.Activity(active.Id, file.Version, 1, id, seconds, default),
                    Is.TypeOf<NoContentResult>());
                db.ClearChangeTracker();
            }

            for (var i = 0; i <= 300; i += 60)
                await Save(i);

            await Save(600);
            var diary = await sender.Send(new GetDiary(user));
            Assert.That(diary.GoalHistory, Has.Count.EqualTo(1));
            Assert.That(diary.Minutes, Is.EqualTo(1));
            for (var i = 660; i <= 840; i += 60)
                await Save(i);

            diary = await sender.Send(new GetDiary(user));
            Assert.That(diary.GoalHistory, Has.Count.EqualTo(2));
            Assert.That(diary.Minutes, Is.EqualTo(5));
            Assert.That(diary.TotalSeconds, Is.EqualTo(600));
        });
    }

    [Test]
    public async Task OutOfOrderCheckpointsCountTheUnionOfTimeAndPdfPages()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var sender = services.GetRequiredService<ISender>();
            var timer = new ReadingTimerController(sender, _currentUser);
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id);
            var file = new ReaderFile
            {
                ActiveBook = active,
                ActiveBookId = active.Id,
                Version = Guid.NewGuid(),
                FileName = "book.pdf",
                Content = [1],
                PageCount = 100
            };
            db.ReaderFiles.Add(file);
            await db.SaveChangesAsync();

            var first = Guid.NewGuid();
            var second = Guid.NewGuid();
            Task<IActionResult> Save(Guid id, int seconds) =>
                timer.Activity(active.Id, file.Version, 1, id, seconds, default);

            await Save(first, 0);
            now = now.AddSeconds(15);
            await Save(second, 0);
            now = now.AddSeconds(30);
            await db.ActiveBooks.ExecuteUpdateAsync(set => set.SetProperty(b => b.ReadingFraction, .1));
            await Save(second, 30);
            await Save(first, 30);
            var summary = await sender.Send(new GetDiary(_currentUser.Id));
            Assert.That(summary.TotalSeconds, Is.EqualTo(45));
            Assert.That(summary.PagesPerHour, Is.EqualTo(800));

            var reader = new ReaderPositionController(sender, _currentUser);
            var lastPage = new PositionUpdate(file.Version, file.PositionVersion, "page:15", .15, 15, second);
            Assert.That(await reader.Put(active.Id, lastPage, default), Is.TypeOf<OkObjectResult>());
            summary = await sender.Send(new GetDiary(_currentUser.Id));
            Assert.That(summary.PagesPerHour, Is.EqualTo(1200));
        });
    }

    [Test]
    public async Task PaperFinishRequiresCurrentVersionAndRecordsOnlyOneAdvance()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var sender = services.GetRequiredService<ISender>();
            var timer = new ReadingTimerController(sender, _currentUser);
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = await sender.Send(new CreatePaperBook(book.Id, _currentUser.Id, 100, 10));
            var start = Read(await timer.Start(active.ActiveBookId, default));
            var stale = start.BookUpdatedAt;
            await sender.Send(new UpdatePaperPage(start.ActiveBookId, _currentUser.Id, 20, stale));
            Assert.That(await timer.Finish(start.Id, start.Version, default, 50, stale),
                Is.TypeOf<ConflictObjectResult>());
            var current = Read(await timer.Current(default));
            Assert.That(await timer.Finish(start.Id, start.Version, default, 101, current.BookUpdatedAt),
                Is.TypeOf<BadRequestObjectResult>());
            Assert.That(await timer.Finish(start.Id, start.Version, default, 50, current.BookUpdatedAt),
                Is.TypeOf<OkObjectResult>());
            Assert.That(await timer.Finish(start.Id, start.Version, default, 70, current.BookUpdatedAt),
                Is.TypeOf<ConflictObjectResult>());
            Assert.That(await db.ReadingEvents.CountAsync(), Is.EqualTo(2));
            Assert.That(await db.ActiveBooks.Select(b => b.ReadingFraction).SingleAsync(), Is.EqualTo(.5));
            Assert.That(await db.ReadingSessions.Select(s => s.EndProgress).SingleAsync(), Is.EqualTo(.5));
            Assert.That(await db.ReadingSessions.Select(s => s.PageCount).SingleAsync(), Is.EqualTo(100));
        });
    }

    private static TimerSnapshot Read(IActionResult result) => (TimerSnapshot)((OkObjectResult)result).Value!;
}
