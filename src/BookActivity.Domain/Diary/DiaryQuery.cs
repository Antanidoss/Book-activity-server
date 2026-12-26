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
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);

    public async Task<DiarySummary> Handle(GetDiary request, CancellationToken ct)
    {
        var user = request.UserId;
        var summary = await cache.GetForUserAsync(CatalogPart.Diary, user, "summary", Lifetime,
            () => LoadSummaryAsync(user, ct), ct);
        if (request.ActiveBookIds is { Length: 0 })
        {
            return summary;
        }

        var ids = request.ActiveBookIds?.Distinct().Order().ToArray();
        var key = ids == null ? "all" : string.Join(",", ids);
        var entries = await cache.GetForUserAsync(CatalogPart.Diary, user,
            (key, summary.Today, summary.Goals.TimeZone), Lifetime, () => LoadEntriesAsync(user, ids, summary, ct), ct);

        return summary with
        {
            Entries = entries
        };
    }

    private static TimeZoneInfo Zone(GoalsInput goals) =>
        goals.TimeZone.Length == 0 ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(goals.TimeZone);

    private async Task<DiarySummary> LoadSummaryAsync(Guid userId, CancellationToken ct)
    {
        var goals = await db.ReadingGoals.Where(g => g.UserId == userId)
            .Select(g => new GoalsInput(g.Pages, g.Minutes, g.Days, g.Books, g.TimeZone))
            .SingleOrDefaultAsync(ct) ?? new GoalsInput(null, null, null, null, "");
        var zone = Zone(goals);
        DateOnly Local(DateTime utc) => ReadingDays.Local(utc, zone);
        var today = Local(DateTime.UtcNow);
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
            if (Local(period.FinishedAt.Value).Year == today.Year)
            {
                thisYear.Add(period.BookId);
            }
        }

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
        var missingPages = new List<(Guid Id, double Delta)>();
        var events = from entry in db.ReadingEvents
                     join book in db.ActiveBooks on entry.ActiveBookId equals book.Id
                     where book.UserId == userId && entry.UserId == userId && entry.ProgressDelta > 0
                     select new
                     {
                         entry.ActiveBookId,
                         entry.Timestamp,
                         entry.ProgressDelta,
                         entry.Pages
                     };
        await foreach (var entry in events.AsAsyncEnumerable().WithCancellation(ct))
        {
            var date = Local(entry.Timestamp);
            if (date > today)
            {
                continue;
            }

            days.Add(date);
            if (date == today)
            {
                if (entry.Pages.HasValue)
                {
                    pages += entry.Pages.Value;
                }
                else
                {
                    missingPages.Add((entry.ActiveBookId, entry.ProgressDelta.Value));
                }
            }
        }

        if (missingPages.Count > 0)
        {
            var ids = missingPages.Select(x => x.Id).Distinct().ToArray();
            var counts = await db.ActiveBooks.Where(b => b.UserId == userId && ids.Contains(b.Id))
                .Select(b => new
                {
                    b.Id,
                    Pages = b.PaperPageCount ?? db.ReaderFiles.Where(f => f.ActiveBookId == b.Id)
                        .Select(f => f.PageCount).FirstOrDefault()
                }).ToDictionaryAsync(b => b.Id, b => b.Pages ?? 0, ct);
            pages += missingPages.Sum(x => (int)Math.Round(x.Delta * counts.GetValueOrDefault(x.Id)));
        }

        var (streak, record) = ReadingDays.Streak(days, today);
        var seconds = sessions.Where(s => (s.GoalDay ?? Local(s.FinishedAt.Value)) == today)
            .Sum(s => (long)(s.GoalSeconds ?? s.DurationSeconds));
        var timedSeconds = timed.Sum(s => (long)s.DurationSeconds);
        return new DiarySummary(goals, today, pages, seconds / 60, days.Count(d => d >= monday), thisYear.Count,
            streak, record, days.Contains(today), completed.Count, totalReadings,
            sessions.Sum(s => (long)s.DurationSeconds), sessions.Count,
            pageSeconds == 0 ? null : Math.Round(timedPages * 3600 / pageSeconds), [], goalHistory,
            timedSeconds >= 3600 && timedBooks > 0 ? timedBooks * 3600 / timedSeconds : null);
    }

    private async Task<List<DiaryEntry>> LoadEntriesAsync(Guid userId, Guid[] ids, DiarySummary summary,
        CancellationToken ct)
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
        var durations = await db.ReadingSessions
            .Where(s => s.UserId == userId && bookIds.Contains(s.ActiveBookId) &&
                s.FinishedAt != null && s.DurationSeconds > 0)
            .GroupBy(s => new { s.ActiveBookId, s.ReadingNumber })
            .Select(g => new
            {
                g.Key.ActiveBookId,
                g.Key.ReadingNumber,
                Seconds = g.Sum(s => (long)s.DurationSeconds)
            })
            .ToDictionaryAsync(g => (g.ActiveBookId, g.ReadingNumber), g => g.Seconds, ct);
        var recent = new Dictionary<Guid, Dictionary<DateOnly, double>>();
        // Include the full first local day even across offset changes.
        var since = today.AddDays(-14).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var events = db.ReadingEvents.Where(e => e.UserId == userId && bookIds.Contains(e.ActiveBookId)
                && e.ProgressDelta > 0 && e.Timestamp >= since)
            .Select(e => new { e.ActiveBookId, e.ReadingNumber, e.Timestamp, e.ProgressDelta });
        await foreach (var entry in events.AsAsyncEnumerable().WithCancellation(ct))
        {
            var date = Local(entry.Timestamp);
            var book = books[entry.ActiveBookId];
            if (entry.ReadingNumber == book.ReadingNumber && date >= today.AddDays(-13) && date <= today)
            {
                if (!recent.TryGetValue(book.Id, out var progress))
                {
                    recent[book.Id] = progress = new();
                }

                progress[date] = progress.GetValueOrDefault(date) + entry.ProgressDelta.Value;
            }
        }

        var entries = new List<DiaryEntry>();
        foreach (var group in periods.GroupBy(r => r.ActiveBookId))
        {
            var book = books[group.Key];
            var history = group.Select(r => new ReadingPeriod(r.Number, Local(r.StartedAt),
                r.FinishedAt.HasValue ? Local(r.FinishedAt.Value) : null,
                durations.GetValueOrDefault((book.Id, r.Number)))).ToList();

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

        return entries;
    }
}
