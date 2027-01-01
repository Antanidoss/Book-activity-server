using BookActivity.Common.Test;
using BookActivity.Domain.Commands.ReaderFiles;
using BookActivity.Domain.Commands.ReaderPosition;
using BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatistic;
using BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatisticByDay;
using BookActivity.Domain.Diary;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public class DiaryTests : BaseTest
{
    [Test]
    public async Task MonthlyCardCountsLocalDaysKnownPagesAndDistinctFinishedBooks()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var api = services.GetRequiredService<ISender>();
            var user = _currentUser.Id;
            db.ReadingGoals.Add(new ReadingGoal { UserId = user, TimeZone = "Pacific/Kiritimati" });
            var start = new DateTime(2024, 1, 31, 10, 0, 0, DateTimeKind.Utc);
            var first = await DbDataCreator.CreateBookAsync(db);
            var second = await DbDataCreator.CreateBookAsync(db, "Second", authorIds: [], categoryIds: []);
            var book = new ActiveBook(first.Id, user)
            {
                TimeOfCreation = start,
                ReadingFraction = 1,
                PaperPageCount = 100
            };
            var other = new ActiveBook(second.Id, user);
            db.ActiveBooks.AddRange(book, other);
            db.ReaderFiles.Add(new ReaderFile
            {
                ActiveBookId = other.Id,
                FileName = "replacement.pdf",
                Content = [1],
                PageCount = 400,
                Version = Guid.NewGuid()
            });
            db.BookReadings.Add(new BookReading
            {
                ActiveBookId = book.Id,
                Number = 2,
                StartedAt = start,
                FinishedAt = start.AddDays(28)
            });

            ReadingEvent Entry(ActiveBook active, int day, int? pages = null, double delta = .1) => new()
            {
                UserId = user,
                ActiveBookId = active.Id,
                BookId = active.BookId,
                Timestamp = start.AddDays(day),
                ProgressDelta = delta,
                Pages = pages
            };

            db.ReadingEvents.AddRange(Entry(book, -1), Entry(book, 0), Entry(book, 0, 7),
                Entry(other, 1), Entry(book, 2, 10, -.1), Entry(book, 28), Entry(book, 29));
            await db.SaveChangesAsync();

            var query = new GetReadingMonth(user, new DateOnly(2024, 2, 1));
            var month = await api.Send(query);
            Assert.That(month.Books, Is.EqualTo(1));
            Assert.That(month.Pages, Is.EqualTo(27));
            Assert.That(month.IncompletePages, Is.True);
            Assert.That(month.Days, Is.EqualTo(3));
            Assert.That(month.Streak, Is.EqualTo(2));
            Assert.That(month.Titles, Is.EquivalentTo(new[] { first.Title, second.Title }));
            var empty = await api.Send(query with
            {
                UserId = Guid.NewGuid()
            });
            Assert.That(empty.Titles, Is.Empty);
            Assert.That(empty.Books, Is.Zero);
            Assert.That(empty.Days, Is.Zero);
            var march = await api.Send(query with
            {
                Month = query.Month.AddMonths(1)
            });
            Assert.That(march.Pages, Is.EqualTo(10));
            Assert.That(march.IncompletePages, Is.False);
            Assert.That(march.Books, Is.Zero);

            var added = await DbDataCreator.CreateBookAsync(db, "Finished", authorIds: [], categoryIds: []);
            db.ActiveBooks.Add(new ActiveBook(added.Id, user)
            {
                TimeOfCreation = start.AddMonths(2),
                ReadingFraction = 1
            });
            await db.SaveChangesAsync();
            var april = await api.Send(query with
            {
                Month = query.Month.AddMonths(2)
            });
            Assert.That(april.Books, Is.EqualTo(1));
            Assert.That(april.Days, Is.Zero);
            Assert.That(april.IncompletePages, Is.True);
        });
    }

    [Test]
    public async Task DiaryPageIncludesOnlyRequestedOwnedBooksAndKeepsLifetimeTotals()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var api = services.GetRequiredService<ISender>();
            var user = _currentUser.Id;
            var first = new ActiveBook((await DbDataCreator.CreateBookAsync(db)).Id, user);
            var book = await DbDataCreator.CreateBookAsync(db, "Second", authorIds: [], categoryIds: []);
            var second = new ActiveBook(book.Id, user) { PaperPageCount = 100 };
            db.ActiveBooks.AddRange(first, second);
            await db.SaveChangesAsync();
            await api.Send(new UpdatePaperPage(second.Id, user, 100, null));

            var totals = await api.Send(new GetDiary(user, []));
            Assert.That(totals.Entries, Is.Empty);
            Assert.That(totals.TotalReadings, Is.EqualTo(1));
            Assert.That(totals.Pages, Is.EqualTo(100));
            var page = new GetDiary(user, [first.Id, Guid.NewGuid()]);
            var result = await api.Send(page);
            Assert.That(result.Entries.Single().ActiveBookId, Is.EqualTo(first.Id));
            Assert.That(result.TotalReadings, Is.EqualTo(totals.TotalReadings));
            Assert.That((await api.Send(new GetDiary(Guid.NewGuid(), [first.Id]))).Entries, Is.Empty);
            Assert.That((await api.Send(new GetDiary(user))).Entries, Has.Count.EqualTo(2));
            Assert.That(await api.Send(new Reread(user, second.Id, 1)), Is.True);
            var history = (await api.Send(new GetDiary(user, [second.Id]))).Entries.Single().History;
            Assert.That(history.Select(r => r.Number), Is.EqualTo(new[] { 2, 1 }));
            Assert.That(history.Last().Finished, Is.Not.Null);
        });
    }

    [Test]
    public void DiaryPageRejectsOversizeAndEmptyIds()
    {
        var validator = new GetDiaryValidation();
        var user = Guid.NewGuid();
        Assert.That(validator.Validate(new GetDiary(user, [Guid.Empty])).IsValid, Is.False);
        var ids = Enumerable.Range(0, 41).Select(_ => Guid.NewGuid()).ToArray();
        Assert.That(validator.Validate(new GetDiary(user, ids)).IsValid, Is.False);
        Assert.That(validator.Validate(new GetDiary(user, ids[..40])).IsValid, Is.True);
    }

    [Test]
    public async Task DiaryAndRecordSelectDistinctLocalDaysAcrossSpringForward()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var user = _currentUser.Id;
            db.ReadingGoals.Add(new ReadingGoal { UserId = user, TimeZone = "Eastern Standard Time" });
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, user);
            db.ActiveBooks.Add(active);
            var midnight = new DateTime(2021, 3, 14, 5, 0, 0, DateTimeKind.Utc);
            foreach (var hour in new[] { -1, 0, 1, 23, 47 })
            {
                db.ReadingEvents.Add(new ReadingEvent
                {
                    UserId = user,
                    ActiveBookId = active.Id,
                    BookId = book.Id,
                    Timestamp = midnight.AddHours(hour),
                    ProgressDelta = .1
                });
            }

            await db.SaveChangesAsync();
            using var capture = new SqlCapture(db.Database.GetDbConnection().Database);
            using var scope = services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<IDbContext>();
            Assert.That(await ReadingDays.RecordAsync(context, user, default), Is.EqualTo(4));
            var diary = await scope.ServiceProvider.GetRequiredService<ISender>().Send(new GetDiary(user));
            Assert.That(diary.Record, Is.EqualTo(4));
            Assert.That(diary.Streak, Is.Zero);
            Assert.That(capture.Commands.Count(sql => sql.Contains("reading_events") &&
                sql.Contains("SELECT DISTINCT")), Is.EqualTo(2));
        });
    }

    [Test]
    public async Task DiaryRoundsEachEventAndGroupsOnlyTheCurrentReadingsLastFourteenDays()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var user = _currentUser.Id;
            var zone = TimeZoneInfo.FindSystemTimeZoneById("Pacific/Kiritimati");
            db.ReadingGoals.Add(new ReadingGoal { UserId = user, TimeZone = zone.Id });
            var today = ReadingDays.Local(DateTime.UtcNow, zone);
            var midnight = TimeZoneInfo.ConvertTimeToUtc(today.ToDateTime(TimeOnly.MinValue), zone);
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, user)
            {
                TimeOfCreation = midnight.AddDays(-20),
                PaperPageCount = 20,
                ReadingNumber = 2,
                ReadingFraction = .5
            };
            db.ActiveBooks.Add(active);
            ReadingEvent Entry(int day, int reading = 2, int? pages = null, double delta = .125) => new()
            {
                UserId = user,
                ActiveBookId = active.Id,
                BookId = book.Id,
                Timestamp = midnight.AddDays(day),
                ReadingNumber = reading,
                Pages = pages,
                ProgressDelta = delta
            };
            db.ReadingEvents.AddRange(Entry(-14), Entry(-13), Entry(-2, 1), Entry(-1),
                Entry(0), Entry(0), Entry(0, 1, 7), Entry(0, pages: 9, delta: -.1), Entry(1));
            await db.SaveChangesAsync();

            using var capture = new SqlCapture(db.Database.GetDbConnection().Database);
            using var scope = services.CreateScope();
            var diary = await scope.ServiceProvider.GetRequiredService<ISender>().Send(new GetDiary(user));
            Assert.That(diary.Streak, Is.EqualTo(3));
            Assert.That(diary.Pages, Is.EqualTo(11));
            Assert.That(diary.Entries.Single().DailyFraction, Is.EqualTo(.5 / 14));
            Assert.That(capture.Commands.Any(sql => sql.Contains("reading_events") &&
                sql.Contains("GROUP BY")), Is.True);
        });
    }

    [Test]
    public async Task DiaryCombinesOverlapsPerReadingAndCountsUntimedSessionsOnlyForDuration()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var user = _currentUser.Id;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, user) { ReadingNumber = 2 };
            db.ActiveBooks.Add(active);
            var start = DateTime.UtcNow.Date.AddDays(-2);
            ReadingSession Session(int reading, int minute, double? end) => new()
            {
                UserId = user,
                ActiveBookId = active.Id,
                ReadingNumber = reading,
                StartedAt = start.AddMinutes(minute),
                FinishedAt = start.AddMinutes(minute + 15),
                DurationSeconds = 900,
                PageCount = 100,
                EndProgress = end
            };
            db.ReadingSessions.AddRange(Session(2, 20, .5), Session(1, 0, .25),
                Session(2, 0, .25), Session(2, 10, .375), Session(2, 35, .25), Session(2, 50, null));
            await db.SaveChangesAsync();

            var diary = await services.GetRequiredService<ISender>().Send(new GetDiary(user));
            Assert.That(diary.TotalSeconds, Is.EqualTo(5400));
            Assert.That(diary.SessionCount, Is.EqualTo(6));
            Assert.That(diary.Entries.Single().History.Single().Seconds, Is.EqualTo(4500));
            Assert.That(diary.PagesPerHour, Is.EqualTo(80));
            Assert.That(diary.BooksPerHour, Is.EqualTo(.8));
        });
    }

    [Test]
    public async Task MovingOneSessionAcrossLocalMidnightCannotEarnTwoDays()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var api = services.GetRequiredService<ISender>();
            var user = _currentUser.Id;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, user);
            db.ActiveBooks.Add(active);
            var end = DateTime.UtcNow;
            var session = new ReadingSession
            {
                UserId = user,
                ActiveBookId = active.Id,
                ReadingNumber = 1,
                StartedAt = end.AddMinutes(-5),
                FinishedAt = end,
                DurationSeconds = 300
            };
            db.ReadingSessions.Add(session);
            await db.SaveChangesAsync();

            await api.Send(new SaveGoals(user, new GoalsInput(null, 5, null, null, "UTC")));
            var zone = end.Hour < 12 ? "Etc/GMT+12" : "Pacific/Kiritimati";
            await api.Send(new SaveReadingTimeZone(user, zone));
            var diary = await api.Send(new GetDiary(user));
            Assert.That(diary.GoalHistory, Has.Count.EqualTo(1));
            Assert.That(diary.Minutes, Is.Zero);
            await api.Send(new SaveReadingTimeZone(user, "UTC"));
            Assert.That((await api.Send(new GetDiary(user))).Minutes, Is.EqualTo(5));
        });
    }

    [Test]
    public async Task GoalChangesCountOnlyTheCurrentLocalPeriodAndForecastUsesTimedProgress()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var api = services.GetRequiredService<ISender>();
            var user = _currentUser.Id;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, user);
            db.ActiveBooks.Add(active);
            var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Minsk");
            var today = ReadingDays.Local(DateTime.UtcNow, zone);
            var midnight = TimeZoneInfo.ConvertTimeToUtc(today.ToDateTime(TimeOnly.MinValue), zone);
            foreach (var end in new[] { midnight.AddMinutes(-1), midnight.AddMinutes(1) })
            {
                db.ReadingSessions.Add(new ReadingSession
                {
                    UserId = user,
                    ActiveBookId = active.Id,
                    ReadingNumber = 1,
                    StartedAt = end.AddMinutes(-30),
                    FinishedAt = end,
                    DurationSeconds = 1800,
                    StartProgress = .1,
                    EndProgress = .2
                });
            }

            await db.SaveChangesAsync();
            var input = new GoalsInput(null, 31, null, null, zone.Id);
            await api.Send(new SaveGoals(user, input));
            var diary = await api.Send(new GetDiary(user));
            Assert.That(diary.GoalHistory, Is.Empty);
            Assert.That(diary.BooksPerHour, Is.EqualTo(.1).Within(.0001));
            await api.Send(new SaveGoals(user, input with
            {
                Minutes = 30
            }));
            await api.Send(new SaveGoals(user, input));
            diary = await api.Send(new GetDiary(user));
            Assert.That(diary.GoalHistory.Single(), Is.EqualTo(new CompletedGoal("minutes", today, 30)));
        });
    }

    [Test]
    public async Task CompletedMinutesAndSpeedSurviveFileRemoval()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var api = services.GetRequiredService<ISender>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var user = _currentUser.Id;
            var active = new ActiveBook(book.Id, user);
            db.ActiveBooks.Add(active);
            db.ReadingSessions.Add(new ReadingSession
            {
                UserId = user,
                ActiveBookId = active.Id,
                ReadingNumber = 1,
                StartedAt = DateTime.UtcNow.AddMinutes(-30),
                FinishedAt = DateTime.UtcNow,
                DurationSeconds = 1800,
                PageCount = 200,
                StartProgress = .2,
                EndProgress = .3
            });
            await db.SaveChangesAsync();

            var summary = await api.Send(new GetDiary(user));
            Assert.That(summary.Minutes, Is.EqualTo(30));
            Assert.That(summary.BooksPerHour, Is.Null);
            Assert.That(summary.PagesPerHour, Is.EqualTo(40));
            Assert.That(summary.Entries.Single().History.Single().Seconds, Is.EqualTo(1800));
            Assert.That(summary.Streak, Is.Zero);
        });
    }

    [Test]
    [Category("FreshDatabase")]
    public async Task MigrationKeepsTheOriginalProgressAndCompletionDate()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 1 };
            var completed = DateTime.UtcNow.Date.AddDays(-5);
            db.ActiveBooks.Add(active);
            db.ReadingEvents.Add(new ReadingEvent
            {
                UserId = _currentUser.Id,
                ActiveBookId = active.Id,
                BookId = book.Id,
                ProgressDelta = .5,
                Timestamp = completed
            });
            await db.SaveChangesAsync();
            await db.Database.MigrateAsync("20261216082146_AddEmailChallenges");
            await db.Database.MigrateAsync();

            var diary = await services.GetRequiredService<ISender>().Send(new GetDiary(_currentUser.Id));
            Assert.That(diary.Entries.Single().History.Single().Finished, Is.EqualTo(DateOnly.FromDateTime(completed)));
            Assert.That(diary.TotalReadings, Is.EqualTo(1));
            Assert.That(await db.ReadingEvents.AsNoTracking().Select(e => e.ReadingNumber).SingleAsync(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task LocalCalendarAndForecastIncludeBreaksButNotDuplicateDays()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var user = _currentUser.Id;
            var api = services.GetRequiredService<ISender>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Minsk");
            var today = ReadingDays.Local(DateTime.UtcNow, zone);
            var midnight = TimeZoneInfo.ConvertTimeToUtc(today.ToDateTime(TimeOnly.MinValue), zone);
            var active = new ActiveBook(book.Id, user)
            {
                TimeOfCreation = midnight.AddDays(-4),
                ReadingFraction = .5,
                PaperPageCount = 100
            };
            db.ActiveBooks.Add(active);
            foreach (var offset in new[] { -4, -2, -1, -1 })
            {
                db.ReadingEvents.Add(new ReadingEvent
                {
                    UserId = user,
                    ActiveBookId = active.Id,
                    BookId = book.Id,
                    ProgressDelta = .125,
                    Timestamp = midnight.AddDays(offset).AddMinutes(15)
                });
            }

            await db.SaveChangesAsync();
            await api.Send(new SaveGoals(user, new GoalsInput(null, null, 5, null, zone.Id)));
            var summary = await api.Send(new GetDiary(user));
            Assert.That(summary.Streak, Is.EqualTo(2));
            Assert.That(summary.ReadToday, Is.False);
            Assert.That(summary.Entries.Single().Forecast, Is.EqualTo(today.AddDays(5)));
            var day = today.AddDays(-1).ToDateTime(TimeOnly.MinValue);
            var calendarQuery = new GetActiveBookStatisticQuery(user, calendarOnly: true);
            using (var sql = new SqlCapture(db.Database.GetDbConnection().Database))
            {
                var calendar = await api.Send(calendarQuery);
                Assert.That(calendar.Books, Is.Empty);
                Assert.That(calendar.ReadingProgressCalendar.Last().Progress, Is.EqualTo(25));
                Assert.That(calendar.ReadingProgressCalendar.Last().Date, Is.EqualTo(day.ToString("dd-MM-yyyy")));
                Assert.That(sql.Commands.Any(s => s.Contains("active_books")), Is.False);
            }

            var stats = await api.Send(new GetActiveBookStatisticQuery(user));
            Assert.That(stats.Books.Single().DailyProgress.Last().Progress, Is.EqualTo(25));
            Assert.That((await api.Send(calendarQuery)).Books, Is.Empty);
            Assert.That(stats.ReadingProgressCalendar.Last().Date, Is.EqualTo(day.ToString("dd-MM-yyyy")));
            var detail = await api.Send(new GetActiveBooksStatisticByDayQuery(day, user));
            Assert.That(detail.Single().Progress, Is.EqualTo(25));

            var input = new DeadlineInput(1, today.AddDays(3));
            Assert.That(await api.Send(new SetDeadline(Guid.NewGuid(), active.Id, input)), Is.False);
            Assert.That(await api.Send(new SetDeadline(user, active.Id, input with
            {
                Deadline = today.AddDays(-1)
            })),
                Is.False);
            Assert.That(await api.Send(new SetDeadline(user, active.Id, input)), Is.True);
            Assert.That((await api.Send(new GetDiary(user))).Entries.Single().Deadline, Is.EqualTo(input.Deadline));
            await api.Send(new SaveReadingTimeZone(user, "UTC"));
            var shifted = await api.Send(calendarQuery);
            Assert.That(shifted.ReadingProgressCalendar.Last().Date,
                Is.EqualTo(day.AddDays(-1).ToString("dd-MM-yyyy")));
        });
    }

    [Test]
    public async Task GoalsStillWorkInUtcWhenNoDeviceZoneCanBeSaved()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var user = _currentUser.Id;
            var api = services.GetRequiredService<ISender>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, user);
            db.ActiveBooks.Add(active);
            var today = DateTime.UtcNow.Date;
            db.ReadingEvents.AddRange(Enumerable.Range(1, 3).Select(day => new ReadingEvent
            {
                UserId = user,
                ActiveBookId = active.Id,
                BookId = book.Id,
                ProgressDelta = .1,
                Timestamp = today.AddDays(-day)
            }));
            await db.SaveChangesAsync();

            Assert.That(await api.Send(new SaveReadingTimeZone(user, null)), Is.False);
            var goals = new GoalsInput(null, 15, null, null);
            Assert.That(await api.Send(new SaveGoals(user, goals)), Is.True);
            var summary = await api.Send(new GetDiary(user));
            Assert.That(summary.Goals, Is.EqualTo(goals with
            {
                TimeZone = "UTC"
            }));
            var awards = await db.AchievementProfiles.AsNoTracking().SingleAsync(p => p.UserId == user);
            Assert.That(awards.EarnedIds, Does.Contain("streak-3"));
        });
    }

    [Test]
    public async Task ChangingOnlyTheZoneRebuildsTheCalendarAndPreservesEarnedStreaks()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var user = _currentUser.Id;
            var api = services.GetRequiredService<ISender>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, user);
            db.ActiveBooks.Add(active);
            var day = DateTime.UtcNow.Date.AddDays(-7);
            foreach (var hour in new[] { 12, 23, 47 })
            {
                db.ReadingEvents.Add(new ReadingEvent
                {
                    UserId = user,
                    ActiveBookId = active.Id,
                    BookId = book.Id,
                    ProgressDelta = .1,
                    Timestamp = day.AddHours(hour)
                });
            }

            await db.SaveChangesAsync();
            var calendar = new GetActiveBookStatisticQuery(user);
            Assert.That((await api.Send(calendar)).ReadingProgressCalendar.Count(), Is.EqualTo(2));
            var minsk = new SaveReadingTimeZone(user, "Europe/Minsk");
            Assert.That(await api.Send(minsk), Is.True);
            Assert.That(await api.Send(minsk), Is.True);
            Assert.That((await api.Send(calendar)).ReadingProgressCalendar.Count(), Is.EqualTo(3));
            Assert.That((await api.Send(new GetDiary(user))).Record, Is.EqualTo(3));
            Assert.That(await api.Send(new SaveReadingTimeZone(user, "UTC")), Is.True);
            Assert.That((await api.Send(new GetDiary(user))).Record, Is.EqualTo(2));
            var awards = await db.AchievementProfiles.AsNoTracking().SingleAsync(p => p.UserId == user);
            Assert.That(awards.EarnedIds, Does.Contain("streak-3"));
        });
    }

    [Test]
    public async Task RereadingResetsOnlyThePositionAndRejectsPreviousSaves()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var api = services.GetRequiredService<ISender>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 1 };
            db.ActiveBooks.Add(active);
            var file = new ReaderFile
            {
                ActiveBookId = active.Id,
                FileName = "book.pdf",
                Content = [1],
                PageCount = 70,
                Position = "page:70",
                FarthestPageRead = 70,
                Version = Guid.NewGuid(),
                PositionVersion = Guid.NewGuid()
            };
            db.ReaderFiles.Add(file);
            db.ReaderNotes.Add(new ReaderNote { ActiveBookId = active.Id, Text = "Keep me" });
            await db.SaveChangesAsync();

            var command = new Reread(_currentUser.Id, active.Id, 1);
            Assert.That(await api.Send(command), Is.True);
            var next = await db.ReaderFiles.AsNoTracking().SingleAsync();
            var state = await api.Send(new GetReaderPosition(active.Id, _currentUser.Id));
            Assert.That(state.Data.ReadingNumber, Is.EqualTo(2));
            Assert.That(next.Position, Is.Null);
            Assert.That(next.FarthestPageRead, Is.Zero);
            Assert.That(next.Version, Is.EqualTo(file.Version));
            Assert.That(await db.ReaderNotes.CountAsync(), Is.EqualTo(1));
            var input = new ReaderPositionInput(file.Version, file.PositionVersion, "page:70", 1, 70);
            var stale = await api.Send(new UpdateReaderPosition(active.Id, _currentUser.Id, input));
            Assert.That(stale.Status, Is.EqualTo(ReaderPositionStatus.Conflict));
            var current = input with
            {
                PositionVersion = next.PositionVersion,
                Page = 7,
                Position = "page:7"
            };
            await api.Send(new UpdateReaderPosition(active.Id, _currentUser.Id, current));
            Assert.That((await api.Send(new GetDiary(_currentUser.Id))).Pages, Is.EqualTo(7));
        });
    }

    [Test]
    public async Task RereadingPreservesCompletionsAndSeparatesProgress()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var user = _currentUser.Id;
            var api = services.GetRequiredService<ISender>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, user) { PaperPageCount = 100 };
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            var id = active.Id;
            Assert.That(await api.Send(new Reread(user, id, 1)), Is.False);
            await api.Send(new UpdatePaperPage(id, user, 100, null));
            Assert.That(await api.Send(new Reread(Guid.NewGuid(), id, 1)), Is.False);
            Assert.That(await api.Send(new Reread(user, id, 1)), Is.True);
            Assert.That(await api.Send(new Reread(user, id, 1)), Is.False);
            var diary = await api.Send(new GetDiary(user));
            Assert.That(diary.Books, Is.EqualTo(1));
            Assert.That(diary.Entries.Single().Number, Is.EqualTo(2));
            Assert.That(diary.Entries.Single().History.Count, Is.EqualTo(2));
            var stale = await api.Send(new UpdatePaperPage(id, user, 100, null));
            Assert.That(stale.Status, Is.EqualTo(ReaderFileStatus.Conflict));
            var version = await db.ActiveBooks.Select(b => b.TimeOfUpdate).SingleAsync();
            await api.Send(new UpdatePaperPage(id, user, 100, new DateTimeOffset(version)));
            diary = await api.Send(new GetDiary(user));
            Assert.That(diary.TotalReadings, Is.EqualTo(2));
            Assert.That(diary.Books, Is.EqualTo(1));
            Assert.That(diary.Pages, Is.EqualTo(200));
            Assert.That(await db.ReadingEvents.Select(e => e.ReadingNumber).ToArrayAsync(),
                Is.EquivalentTo(new[] { 1, 2 }));
        });
    }

    [Test]
    public async Task GoalsArePrivateAndValidatedAndCanBeDisabled()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var api = services.GetRequiredService<ISender>();
            var user = _currentUser.Id;
            var goals = new GoalsInput(20, 15, 5, 24, "Europe/Minsk");
            Assert.That(await api.Send(new SaveGoals(user, goals with
            {
                Days = 8
            })), Is.False);
            Assert.That(await api.Send(new SaveGoals(user, goals with
            {
                Pages = 0
            })), Is.False);
            Assert.That(await api.Send(new SaveGoals(user, goals with
            {
                TimeZone = "bad/zone"
            })), Is.False);
            Assert.That(await api.Send(new SaveGoals(user, goals)), Is.True);
            Assert.That((await api.Send(new GetDiary(user))).Goals, Is.EqualTo(goals));
            Assert.That((await api.Send(new GetDiary(Guid.NewGuid()))).Goals.Pages, Is.Null);
            Assert.That(await api.Send(new SaveGoals(user, goals with
            {
                Pages = null
            })), Is.True);
            Assert.That((await api.Send(new GetDiary(user))).Goals.Pages, Is.Null);
        });
    }
}
