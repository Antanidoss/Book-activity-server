using BookActivity.Domain.Achievements;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Diary;

internal static class GoalHistory
{
    internal static async Task<TimeZoneInfo> CheckAsync(IDbContext db, Guid userId, string kind,
        DateTime utc, CancellationToken ct)
    {
        // A finished book can already hold the award lock. Use the same lock for goals to avoid inversion.
        await AchievementAwards.LockAsync(db, userId, ct);
        var goals = await db.ReadingGoals.AsNoTracking().SingleOrDefaultAsync(g => g.UserId == userId, ct);
        if (goals == null)
            return TimeZoneInfo.Utc;

        return await RecordAsync(db, goals, utc, ct, kind);
    }

    internal static async Task<TimeZoneInfo> RecordAsync(IDbContext db, ReadingGoal goals, DateTime utc,
        CancellationToken ct, string kind = null)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(goals.TimeZone);
        var userId = goals.UserId;
        DateOnly Local(DateTime time) => ReadingDays.Local(time, zone);
        var today = Local(utc);
        var monday = ReadingDays.Monday(today);
        var january = new DateOnly(today.Year, 1, 1);

        async Task<bool> Missing(string metric, DateOnly start) =>
            !await db.GoalCompletions.AnyAsync(c =>
                c.UserId == userId && c.Kind == metric && c.PeriodStart == start, ct);

        void Add(string metric, DateOnly start, int target) =>
            db.GoalCompletions.Add(new GoalCompletion
            {
                UserId = userId,
                Kind = metric,
                PeriodStart = start,
                Target = target
            });

        // Narrow by UTC first, then use the diary's local calendar even on days with a midnight DST change.
        if ((kind is null or GoalCompletion.Minutes) && goals.Minutes is int minutes &&
            await Missing(GoalCompletion.Minutes, today))
        {
            var from = utc.Date.AddDays(-1);
            var until = utc.Date.AddDays(2);
            var sessions = await db.ReadingSessions.Where(s => s.UserId == userId && s.DurationSeconds > 0 &&
                (s.GoalDay == today || s.FinishedAt >= from && s.FinishedAt < until)).ToListAsync(ct);
            var local = sessions.Where(s => (s.GoalDay ?? Local(s.FinishedAt.Value)) == today).ToList();
            if (local.Sum(s => (long)(s.GoalSeconds ?? s.DurationSeconds)) >= minutes * 60)
            {
                // Pin credited sessions so changing the time zone cannot use them for a second day.
                foreach (var session in local)
                {
                    session.GoalDay = today;
                    session.GoalSeconds ??= session.DurationSeconds;
                }

                Add(GoalCompletion.Minutes, today, minutes);
                await db.SaveChangesAsync(ct);
                await AchievementAwards.RefreshAsync(db, userId, AchievementCatalog.DailyGoal, ct);
            }
        }

        if ((kind is null or GoalCompletion.Days) && goals.Days is int days &&
            await Missing(GoalCompletion.Days, monday))
        {
            var since = utc.Date.AddDays(-7);
            var dates = await db.ReadingEvents.Where(e => e.UserId == userId && e.ProgressDelta > 0 &&
                e.Timestamp >= since).Select(e => e.Timestamp).ToListAsync(ct);
            if (dates.Select(Local).Where(d => d >= monday && d <= today).Distinct().Count() >= days)
            {
                Add(GoalCompletion.Days, monday, days);
                await db.SaveChangesAsync(ct);
            }
        }

        if ((kind is null or GoalCompletion.Books) && goals.Books is int books &&
            await Missing(GoalCompletion.Books, january))
        {
            var since = january.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddDays(-1);
            var finished = await (from reading in db.BookReadings
                                  join book in db.ActiveBooks on reading.ActiveBookId equals book.Id
                                  where book.UserId == userId && reading.FinishedAt >= since
                                  select new
                                  {
                                      book.BookId,
                                      End = reading.FinishedAt.Value
                                  }).ToListAsync(ct);
            if (finished.Where(r => Local(r.End).Year == today.Year).Select(r => r.BookId).Distinct().Count() >= books)
            {
                Add(GoalCompletion.Books, january, books);
                await db.SaveChangesAsync(ct);
            }
        }

        return zone;
    }
}
