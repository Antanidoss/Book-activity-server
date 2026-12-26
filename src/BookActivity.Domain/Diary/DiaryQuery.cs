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
        var sessions = await db.ReadingSessions
            .Where(s => s.UserId == userId && s.FinishedAt != null && s.DurationSeconds > 0)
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
            }).ToListAsync(ct);
        var durations = sessions.GroupBy(s => (s.ActiveBookId, s.ReadingNumber))
            .ToDictionary(g => g.Key, g => g.Sum(s => (long)s.DurationSeconds));
        var timed = sessions.Where(s => s.EndProgress >= s.StartProgress).ToList();
        var timedPages = 0d;
        var timedBooks = 0d;
        var pageSeconds = 0L;
        foreach (var reading in timed.GroupBy(s => (s.ActiveBookId, s.ReadingNumber)))
        {
            var until = DateTime.MinValue;
            var progress = 0d;
            foreach (var session in reading.OrderBy(s => s.StartedAt))
            {
                // Two tabs may have recorded the same PDF pages.
                if (session.StartedAt >= until)
                {
                    progress = 0;
                }

                var start = Math.Max(progress, session.StartProgress);
                var advance = Math.Max(0, session.EndProgress.Value - start);
                timedBooks += advance;
                if (session.PageCount > 0)
                {
                    timedPages += advance * session.PageCount.Value;
                    pageSeconds += session.DurationSeconds;
                }

                progress = Math.Max(progress, session.EndProgress.Value);
                until = session.FinishedAt.Value > until ? session.FinishedAt.Value : until;
            }
        }

        var days = new HashSet<DateOnly>();
        var pages = 0;
        var recent = new Dictionary<Guid, Dictionary<DateOnly, double>>();
        var events = db.ReadingEvents.Where(e => e.UserId == userId && e.ProgressDelta > 0)
            .Select(e => new { e.ActiveBookId, e.ReadingNumber, e.Timestamp, e.ProgressDelta, e.Pages });
        await foreach (var entry in events.AsAsyncEnumerable().WithCancellation(ct))
        {
            var date = Local(entry.Timestamp);
            if (date > today || !books.TryGetValue(entry.ActiveBookId, out var book))
            {
                continue;
            }

            days.Add(date);
            if (date == today)
            {
                pages += entry.Pages ?? (int)Math.Round(entry.ProgressDelta.Value * (book.PageCount ?? 0));
            }

            if (entry.ReadingNumber == book.ReadingNumber && date >= today.AddDays(-13))
            {
                if (!recent.TryGetValue(book.Id, out var progress))
                {
                    recent[book.Id] = progress = new();
                }

                progress[date] = progress.GetValueOrDefault(date) + entry.ProgressDelta.Value;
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
            if (book.ReadingFraction < 1 && recent.TryGetValue(book.Id, out var progress) && progress.Count >= 3)
            {
                var elapsed = Math.Clamp(today.DayNumber - Local(current.StartedAt).DayNumber + 1, 1, 14);
                pace = progress.Values.Sum() / elapsed;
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
        var seconds = sessions.Where(s => (s.GoalDay ?? Local(s.FinishedAt.Value)) == today)
            .Sum(s => (long)(s.GoalSeconds ?? s.DurationSeconds));
        var timedSeconds = timed.Sum(s => (long)s.DurationSeconds);
        return new DiarySummary(goals, today, pages, seconds / 60, days.Count(d => d >= monday), thisYear.Count,
            streak, record, days.Contains(today), completed.Count, totalReadings,
            sessions.Sum(s => (long)s.DurationSeconds), sessions.Count,
            pageSeconds == 0 ? null : Math.Round(timedPages * 3600 / pageSeconds), entries, goalHistory,
            timedSeconds >= 3600 && timedBooks > 0 ? timedBooks * 3600 / timedSeconds : null);
    }
}
