using BookActivity.Domain.Achievements;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Diary;

public static class ReadingDays
{
    internal static DateOnly Monday(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    public static DateOnly Local(DateTime utc, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, zone));

    public static async Task<TimeZoneInfo> ZoneAsync(IDbContext db, Guid userId, CancellationToken ct)
    {
        var id = await db.ReadingGoals.Where(g => g.UserId == userId).Select(g => g.TimeZone)
            .SingleOrDefaultAsync(ct);

        return id == null ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(id);
    }

    public static (int Current, int Record) Streak(IEnumerable<DateOnly> dates, DateOnly today)
    {
        var current = 0;
        var record = 0;
        DateOnly? previous = null;
        foreach (var date in dates.Where(day => day <= today).Distinct().Order())
        {
            current = previous?.DayNumber == date.DayNumber - 1 ? current + 1 : 1;
            record = Math.Max(record, current);
            previous = date;
        }

        return (previous < today.AddDays(-1) ? 0 : current, record);
    }

    public static async Task<int> RecordAsync(IDbContext db, Guid userId, CancellationToken ct)
    {
        var zone = await ZoneAsync(db, userId, ct);
        var dates = await db.ReadingEvents.Where(e => e.UserId == userId && e.ProgressDelta > 0)
            .Select(e => e.Timestamp).ToArrayAsync(ct);

        return Streak(dates.Select(t => Local(t, zone)), Local(DateTime.UtcNow, zone)).Record;
    }

    internal static async Task CheckAwardAsync(IDbContext db, ReadingEvent entry, CancellationToken ct)
    {
        var zone = await GoalHistory.CheckAsync(db, entry.UserId, GoalCompletion.Days, entry.Timestamp, ct);
        var today = Local(entry.Timestamp, zone);
        var since = entry.Timestamp.AddDays(-2);
        var recent = await db.ReadingEvents.Where(e => e.UserId == entry.UserId && e.Id != entry.Id &&
            e.Timestamp >= since && e.ProgressDelta > 0).OrderByDescending(e => e.Timestamp)
            .Select(e => (DateTime?)e.Timestamp).FirstOrDefaultAsync(ct);

        if (recent.HasValue && Local(recent.Value, zone) == today.AddDays(-1))
        {
            var record = await RecordAsync(db, entry.UserId, ct);
            await AchievementAwards.AwardStreakAsync(db, entry.UserId, record, ct);
        }
    }
}
