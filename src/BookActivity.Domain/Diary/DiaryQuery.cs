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

internal sealed class DiaryQuery(IDbContext db, CatalogCache cache) : IRequestHandler<GetDiary, DiarySummary>
{
    public Task<DiarySummary> Handle(GetDiary request, CancellationToken ct) =>
        cache.GetAsync(CatalogPart.Diary, request.UserId, TimeSpan.FromSeconds(30),
            () => LoadAsync(request.UserId, ct), ct);

    private async Task<DiarySummary> LoadAsync(Guid userId, CancellationToken ct)
    {
        var goals = await db.ReadingGoals.Where(g => g.UserId == userId)
            .Select(g => new GoalsInput(g.Pages, g.Minutes, g.Days, g.Books, g.TimeZone))
            .SingleOrDefaultAsync(ct) ?? new GoalsInput(null, null, null, null, "");
        var zone = goals.TimeZone.Length == 0 ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(goals.TimeZone);
        DateOnly Local(DateTime utc) => ReadingDays.Local(utc, zone);
        var today = Local(DateTime.UtcNow);
        var monday = ReadingDays.Monday(today);
        var goalHistory = await db.GoalCompletions.Where(c => c.UserId == userId)
            .OrderByDescending(c => c.PeriodStart).ThenBy(c => c.Kind)
            .Select(c => new CompletedGoal(c.Kind, c.PeriodStart, c.Target)).ToListAsync(ct);
        var books = await db.ActiveBooks.Where(b => b.UserId == userId)
            .Select(b => new
            {
                b.Id,
                b.BookId,
                b.ReadingFraction,
                b.ReadingNumber,
                PageCount = b.PaperPageCount ?? db.ReaderFiles.Where(f => f.ActiveBookId == b.Id)
                    .Select(f => f.PageCount).FirstOrDefault()
            }).ToDictionaryAsync(b => b.Id, ct);
        var periods = await db.BookReadings.AsNoTracking()
            .Where(r => db.ActiveBooks.Any(b => b.Id == r.ActiveBookId && b.UserId == userId))
            .OrderByDescending(r => r.Number).ToListAsync(ct);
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
            if (!durations.TryGetValue(reading, out var duration))
            {
                coveredUntil = DateTime.MinValue;
            }

            durations[reading] = duration + session.DurationSeconds;
            sessionCount++;
            if ((session.GoalDay ?? Local(session.FinishedAt.Value)) == today)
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

        var zoneId = ReadingDays.ZoneId(zone);
        var events = db.ReadingEvents.Where(e => e.UserId == userId && e.ProgressDelta > 0);
        var owned = events.Where(e => db.ActiveBooks.Any(b => b.Id == e.ActiveBookId && b.UserId == userId));
        var days = await ReadingDays.DistinctDays(owned, zoneId).ToArrayAsync(ct);
        var readToday = days.Contains(today);

        // Bound the index scan in UTC, then check local dates even where midnight is skipped or repeated.
        var midnight = today.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var since = midnight.AddDays(-14);
        var until = midnight.AddDays(2);
        var firstDay = today.AddDays(-13);
        var recentEvents = events.Where(e => e.Timestamp >= since && e.Timestamp < until)
            .Select(e => new
            {
                e.ActiveBookId,
                e.ReadingNumber,
                e.Timestamp,
                e.Pages,
                Day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(e.Timestamp, zoneId)),
                e.ProgressDelta
            });
        var recent = await recentEvents
            .Where(e => e.Day >= firstDay && e.Day <= today)
            .GroupBy(e => new { e.ActiveBookId, e.ReadingNumber })
            .Where(g => g.Select(e => e.Day).Distinct().Count() >= 3)
            .Select(g => new { g.Key.ActiveBookId, g.Key.ReadingNumber, Progress = g.Sum(e => e.ProgressDelta.Value) })
            .ToDictionaryAsync(g => (g.ActiveBookId, g.ReadingNumber), g => g.Progress, ct);

        var pages = 0;
        if (readToday)
        {
            var from = midnight.AddDays(-1);
            var todayEvents = recentEvents.Where(e => e.Timestamp >= from && e.Day == today)
                .Select(e => new { e.ActiveBookId, e.ProgressDelta, e.Pages });
            await foreach (var entry in todayEvents.AsAsyncEnumerable().WithCancellation(ct))
            {
                if (books.TryGetValue(entry.ActiveBookId, out var book))
                {
                    pages += entry.Pages ?? (int)Math.Round(entry.ProgressDelta.Value * (book.PageCount ?? 0));
                }
            }
        }

        var entries = new List<DiaryEntry>();
        var completed = new HashSet<Guid>();
        var thisYear = new HashSet<Guid>();
        var totalReadings = 0;
        foreach (var group in periods.GroupBy(r => r.ActiveBookId))
        {
            if (!books.TryGetValue(group.Key, out var book))
            {
                continue;
            }

            var history = group.Select(r => new ReadingPeriod(r.Number, Local(r.StartedAt),
                r.FinishedAt.HasValue ? Local(r.FinishedAt.Value) : null,
                durations.GetValueOrDefault((book.Id, r.Number)))).ToList();
            foreach (var period in history.Where(p => p.Finished.HasValue))
            {
                totalReadings++;
                completed.Add(book.BookId);
                if (period.Finished.Value.Year == today.Year)
                {
                    thisYear.Add(book.BookId);
                }
            }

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

        var (streak, record) = ReadingDays.Streak(days, today);
        return new DiarySummary(goals, today, pages, seconds / 60, days.Count(d => d >= monday && d <= today),
            thisYear.Count, streak, record, readToday, completed.Count, totalReadings, durations.Values.Sum(), sessionCount,
            pageSeconds == 0 ? null : Math.Round(timedPages * 3600 / pageSeconds), entries, goalHistory,
            timedSeconds >= 3600 && timedBooks > 0 ? timedBooks * 3600 / timedSeconds : null);
    }
}
