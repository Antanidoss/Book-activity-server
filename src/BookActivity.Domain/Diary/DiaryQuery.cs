using BookActivity.Domain.Cache;
using BookActivity.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Diary;

internal sealed class DiaryQuery(IDbContext db, CatalogCache cache, TimeProvider clock)
    : IRequestHandler<GetDiary, DiarySummary>
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);

    private sealed record SessionTotals(long TotalSeconds, int Count, long Minutes, double? PagesPerHour,
        double? BooksPerHour, IReadOnlyDictionary<(Guid, int), long> Durations);

    public async Task<DiarySummary> Handle(GetDiary request, CancellationToken ct)
    {
        var user = request.UserId;
        var goals = await cache.GetForUserAsync(CatalogPart.Diary, user, "goals", Lifetime,
            () => LoadGoalsAsync(user, ct), ct);
        var zone = Zone(goals);
        var today = ReadingDays.Local(clock.GetUtcNow().UtcDateTime, zone);
        var sessions = await cache.GetForUserAsync(CatalogPart.DiarySessions, user, (today, zone.Id), Lifetime,
            () => LoadSessionsAsync(user, today, zone, ct), ct);
        var summary = await cache.GetForUserAsync(CatalogPart.Diary, user, (today, goals, sessions), Lifetime,
            () => LoadSummaryAsync(user, today, goals, sessions, ct), ct);
        if (request.ActiveBookIds is { Length: 0 })
        {
            return summary;
        }

        var ids = request.ActiveBookIds?.Distinct().Order().ToArray();
        var key = ids == null ? "all" : string.Join(",", ids);
        var entries = await cache.GetForUserAsync(CatalogPart.Diary, user, (key, today, zone.Id, sessions), Lifetime,
            () => LoadEntriesAsync(user, ids, summary, sessions, ct), ct);

        return summary with
        {
            Entries = entries
        };
    }

    private static TimeZoneInfo Zone(GoalsInput goals) =>
        goals.TimeZone.Length == 0 ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(goals.TimeZone);

    private async Task<GoalsInput> LoadGoalsAsync(Guid userId, CancellationToken ct) =>
        await db.ReadingGoals.Where(g => g.UserId == userId)
            .Select(g => new GoalsInput(g.Pages, g.Minutes, g.Days, g.Books, g.TimeZone))
            .SingleOrDefaultAsync(ct) ?? new GoalsInput(null, null, null, null, "");

    private async Task<SessionTotals> LoadSessionsAsync(Guid userId, DateOnly today, TimeZoneInfo zone,
        CancellationToken ct)
    {
        var sessions = db.ReadingSessions
            .Where(s => s.UserId == userId && s.FinishedAt != null && s.DurationSeconds > 0)
            .OrderBy(s => s.ActiveBookId).ThenBy(s => s.ReadingNumber).ThenBy(s => s.StartedAt)
            .Select(s => new
            {
                s.ActiveBookId,
                s.ReadingNumber,
                s.StartedAt,
                s.FinishedAt,
                s.GoalDay,
                s.GoalSeconds,
                s.PageCount,
                s.StartProgress,
                s.EndProgress,
                s.DurationSeconds
            });
        var durations = new Dictionary<(Guid, int), long>();
        (Guid, int)? previousReading = null;
        var totalSeconds = 0L;
        var sessionCount = 0;
        var seconds = 0L;
        var timedSeconds = 0L;
        var timedPages = 0d;
        var timedBooks = 0d;
        var pageSeconds = 0L;
        var coveredUntil = DateTime.MinValue;
        var coveredProgress = 0d;
        await foreach (var session in sessions.AsAsyncEnumerable().WithCancellation(ct))
        {
            var reading = (session.ActiveBookId, session.ReadingNumber);
            if (reading != previousReading)
            {
                coveredUntil = DateTime.MinValue;
            }

            previousReading = reading;
            durations[reading] = durations.GetValueOrDefault(reading) + session.DurationSeconds;
            totalSeconds += session.DurationSeconds;
            sessionCount++;
            if ((session.GoalDay ?? ReadingDays.Local(session.FinishedAt.Value, zone)) == today)
            {
                seconds += session.GoalSeconds ?? session.DurationSeconds;
            }

            if (session.EndProgress is not double end || end < session.StartProgress)
            {
                continue;
            }

            // Two tabs may have recorded the same PDF pages.
            if (session.StartedAt >= coveredUntil)
            {
                coveredProgress = 0;
            }

            var advance = Math.Max(0, end - Math.Max(coveredProgress, session.StartProgress));
            timedSeconds += session.DurationSeconds;
            timedBooks += advance;
            if (session.PageCount > 0)
            {
                timedPages += advance * session.PageCount.Value;
                pageSeconds += session.DurationSeconds;
            }

            coveredProgress = Math.Max(coveredProgress, end);
            coveredUntil = session.FinishedAt.Value > coveredUntil ? session.FinishedAt.Value : coveredUntil;
        }

        return new SessionTotals(totalSeconds, sessionCount, seconds / 60,
            pageSeconds == 0 ? null : Math.Round(timedPages * 3600 / pageSeconds),
            timedSeconds >= 3600 && timedBooks > 0 ? timedBooks * 3600 / timedSeconds : null, durations);
    }

    private async Task<DiarySummary> LoadSummaryAsync(Guid userId, DateOnly today, GoalsInput goals,
        SessionTotals sessions, CancellationToken ct)
    {
        var zone = Zone(goals);
        var monday = ReadingDays.Monday(today);
        var goalHistory = await db.GoalCompletions.Where(c => c.UserId == userId)
            .OrderByDescending(c => c.PeriodStart).ThenBy(c => c.Kind)
            .Select(c => new CompletedGoal(c.Kind, c.PeriodStart, c.Target)).ToListAsync(ct);
        var finished = from period in db.BookReadings
                       join book in db.ActiveBooks on period.ActiveBookId equals book.Id
                       where book.UserId == userId && period.FinishedAt != null
                       select new
                       {
                           book.BookId,
                           period.FinishedAt
                       };
        var completed = new HashSet<Guid>();
        var thisYear = new HashSet<Guid>();
        var totalReadings = 0;
        await foreach (var period in finished.AsAsyncEnumerable().WithCancellation(ct))
        {
            totalReadings++;
            completed.Add(period.BookId);
            if (ReadingDays.Local(period.FinishedAt.Value, zone).Year == today.Year)
            {
                thisYear.Add(period.BookId);
            }
        }

        var zoneId = ReadingDays.ZoneId(zone);
        var events = db.ReadingEvents.Where(e => e.UserId == userId && e.ProgressDelta > 0);
        var owned = events.Where(e => db.ActiveBooks.Any(b => b.Id == e.ActiveBookId && b.UserId == userId));
        var days = await ReadingDays.DistinctDays(owned, zoneId).ToArrayAsync(ct);
        var readToday = days.Contains(today);

        // Bound the index scan in UTC, then check local dates even where midnight is skipped or repeated.
        var midnight = today.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var earliest = midnight.AddDays(-1);
        var until = midnight.AddDays(2);
        var pages = 0;
        if (readToday)
        {
            var todayEvents = from entry in events
                              join book in db.ActiveBooks on entry.ActiveBookId equals book.Id
                              where book.UserId == userId && entry.Timestamp >= earliest &&
                                  entry.Timestamp < until &&
                                  DateOnly.FromDateTime(
                                      TimeZoneInfo.ConvertTimeBySystemTimeZoneId(entry.Timestamp, zoneId)) == today
                              select new
                              {
                                  entry.ProgressDelta,
                                  entry.Pages,
                                  PageCount = book.PaperPageCount ?? db.ReaderFiles
                                      .Where(f => f.ActiveBookId == book.Id).Select(f => f.PageCount).FirstOrDefault()
                              };
            await foreach (var entry in todayEvents.AsAsyncEnumerable().WithCancellation(ct))
            {
                pages += entry.Pages ?? (int)Math.Round(entry.ProgressDelta.Value * (entry.PageCount ?? 0));
            }
        }

        var (streak, record) = ReadingDays.Streak(days, today);
        return new DiarySummary(goals, today, pages, sessions.Minutes, days.Count(d => d >= monday && d <= today),
            thisYear.Count, streak, record, readToday, completed.Count, totalReadings, sessions.TotalSeconds,
            sessions.Count, sessions.PagesPerHour, [], goalHistory, sessions.BooksPerHour);
    }

    private async Task<List<DiaryEntry>> LoadEntriesAsync(Guid userId, Guid[] ids, DiarySummary summary,
        SessionTotals sessions, CancellationToken ct)
    {
        var zone = Zone(summary.Goals);
        DateOnly Local(DateTime utc) => ReadingDays.Local(utc, zone);
        var today = summary.Today;
        var owned = db.ActiveBooks.Where(b => b.UserId == userId);
        if (ids != null)
        {
            owned = owned.Where(b => ids.Contains(b.Id));
        }

        var books = await owned
            .Select(b => new
            {
                b.Id,
                b.ReadingFraction,
                b.ReadingNumber,
                PageCount = b.PaperPageCount ?? db.ReaderFiles.Where(f => f.ActiveBookId == b.Id)
                    .Select(f => f.PageCount).FirstOrDefault()
            }).ToDictionaryAsync(b => b.Id, ct);
        if (books.Count == 0)
        {
            return [];
        }

        var bookIds = books.Keys.ToArray();
        var periods = await db.BookReadings.AsNoTracking()
            .Where(r => bookIds.Contains(r.ActiveBookId))
            .OrderByDescending(r => r.Number).ToListAsync(ct);
        var zoneId = ReadingDays.ZoneId(zone);
        var midnight = today.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var events = db.ReadingEvents.Where(e => e.UserId == userId && e.ProgressDelta > 0 &&
            bookIds.Contains(e.ActiveBookId));
        var since = midnight.AddDays(-14);
        var until = midnight.AddDays(2);
        var firstDay = today.AddDays(-13);
        var recentEvents = events.Where(e => e.Timestamp >= since && e.Timestamp < until)
            .Select(e => new
            {
                e.ActiveBookId,
                e.ReadingNumber,
                e.Timestamp,
                Day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(e.Timestamp, zoneId)),
                e.ProgressDelta
            });
        var recent = await recentEvents
            .Where(e => e.Day >= firstDay && e.Day <= today)
            .GroupBy(e => new { e.ActiveBookId, e.ReadingNumber })
            .Where(g => g.Select(e => e.Day).Distinct().Count() >= 3)
            .Select(g => new { g.Key.ActiveBookId, g.Key.ReadingNumber, Progress = g.Sum(e => e.ProgressDelta.Value) })
            .ToDictionaryAsync(g => (g.ActiveBookId, g.ReadingNumber), g => g.Progress, ct);

        var entries = new List<DiaryEntry>();
        foreach (var group in periods.GroupBy(r => r.ActiveBookId))
        {
            var book = books[group.Key];
            var history = group.Select(r => new ReadingPeriod(r.Number, Local(r.StartedAt),
                r.FinishedAt.HasValue ? Local(r.FinishedAt.Value) : null,
                sessions.Durations.GetValueOrDefault((book.Id, r.Number)))).ToList();

            var current = group.First();
            double? pace = null;
            DateOnly? forecast = null;
            if (book.ReadingFraction < 1 && recent.TryGetValue((book.Id, book.ReadingNumber), out var progress))
            {
                var elapsed = Math.Clamp(today.DayNumber - Local(current.StartedAt).DayNumber + 1, 1, 14);
                pace = progress / elapsed;
                var remaining = Math.Ceiling(Math.Round((1 - book.ReadingFraction) / pace.Value, 8));
                if (remaining <= DateOnly.MaxValue.DayNumber - today.DayNumber)
                {
                    forecast = today.AddDays(Math.Max(1, (int)remaining));
                }
            }

            entries.Add(new DiaryEntry(book.Id, book.ReadingNumber, book.PageCount, pace, forecast,
                current.Deadline, history));
        }

        return entries;
    }
}
