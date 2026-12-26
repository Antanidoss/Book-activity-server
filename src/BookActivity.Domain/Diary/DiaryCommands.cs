using BookActivity.Domain.Achievements;
using BookActivity.Domain.Cache;
using BookActivity.Domain.Commands.ReadingTimers;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Diary;

internal sealed class DiaryCommands(IDbContext db, ActiveBookStatisticCache cache) :
    IRequestHandler<SaveGoals, bool>, IRequestHandler<SaveReadingTimeZone, bool>,
    IRequestHandler<Reread, bool>, IRequestHandler<SetDeadline, bool>
{
    public Task<bool> Handle(SaveGoals request, CancellationToken ct) =>
        SaveAsync(request.UserId, request.Input, zoneOnly: false, ct);

    public Task<bool> Handle(SaveReadingTimeZone request, CancellationToken ct) =>
        SaveAsync(request.UserId, new GoalsInput(null, null, null, null, request.TimeZone), zoneOnly: true, ct);

    private async Task<bool> SaveAsync(Guid userId, GoalsInput input, bool zoneOnly, CancellationToken ct)
    {
        if (input == null || !(await new GoalsValidation(zoneOnly).ValidateAsync(input, ct)).IsValid)
        {
            return false;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync(ReadingTimerHandler.TimerLock(userId), ct);
        await AchievementAwards.LockAsync(db, userId, ct);
        var goals = await db.ReadingGoals.SingleOrDefaultAsync(g => g.UserId == userId, ct);
        if (goals == null)
        {
            goals = new ReadingGoal { UserId = userId };
            db.ReadingGoals.Add(goals);
        }

        if (!zoneOnly)
        {
            // Legacy clients submit the page goal and time zone together, including an explicit page reset.
            if (input.TimeZone != null || input.Pages.HasValue)
            {
                goals.Pages = input.Pages;
            }

            goals.Minutes = input.Minutes;
            goals.Days = input.Days;
            goals.Books = input.Books;
        }

        var zone = input.TimeZone ?? goals.TimeZone ?? TimeZoneInfo.Utc.Id;
        var changedZone = goals.TimeZone != zone;
        goals.TimeZone = zone;
        await db.SaveChangesAsync(ct);
        await GoalHistory.RecordAsync(db, goals, DateTime.UtcNow, ct);
        if (changedZone)
        {
            var record = await ReadingDays.RecordAsync(db, userId, ct);
            await AchievementAwards.AwardStreakAsync(db, userId, record, ct);
        }

        await transaction.CommitAsync(ct);
        if (changedZone)
        {
            cache.RemoveActiveBookStatistic(userId);
        }

        return true;
    }

    public async Task<bool> Handle(SetDeadline request, CancellationToken ct)
    {
        var input = request.Input;
        if (input == null || input.Deadline < ReadingDays.Local(DateTime.UtcNow,
            await ReadingDays.ZoneAsync(db, request.UserId, ct)))
        {
            return false;
        }

        var updated = await db.BookReadings
            .Where(r => r.ActiveBookId == request.ActiveBookId && r.Number == input.Number &&
                db.ActiveBooks.Any(b => b.Id == r.ActiveBookId && b.UserId == request.UserId &&
                    b.ReadingNumber == r.Number && b.ReadingFraction < 1))
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.Deadline, input.Deadline), ct) == 1;
        if (updated)
        {
            db.InvalidateAfterCommit(CatalogPart.Diary, request.UserId);
        }

        return updated;
    }

    public async Task<bool> Handle(Reread request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var id = request.ActiveBookId;
        var userId = request.UserId;
        await db.AcquireLockAsync($"reading-timer:{userId}", ct);
        var owned = db.ActiveBooks.Where(b => b.UserId == userId && b.Id == id &&
            b.ReadingNumber == request.Number && b.ReadingFraction == 1);
        if (!await owned.AnyAsync(ct) ||
            await db.ReadingSessions.AnyAsync(s => s.ActiveBookId == id && s.FinishedAt == null, ct))
        {
            return false;
        }

        // Match the reader's lock order and invalidate saves from tabs still on the last page.
        var version = Guid.NewGuid();
        await db.ReaderFiles.Where(f => f.ActiveBookId == id).ExecuteUpdateAsync(set => set
            .SetProperty(f => f.Position, (string)null)
            .SetProperty(f => f.FarthestPageRead, 0)
            .SetProperty(f => f.PositionVersion, version), ct);

        var now = DateTime.UtcNow;
        var next = request.Number + 1;
        var updated = await owned.ExecuteUpdateAsync(set => set
            .SetProperty(b => b.ReadingNumber, next)
            .SetProperty(b => b.ReadingFraction, 0d)
            .SetProperty(b => b.ProgressRestorePending, false)
            .SetProperty(b => b.TimeOfUpdate, now), ct);
        if (updated != 1)
        {
            return false;
        }

        db.BookReadings.Add(new BookReading { ActiveBookId = id, Number = next, StartedAt = now });
        await db.SaveChangesAsync(ct);
        db.InvalidateAfterCommit(CatalogPart.LibraryPage, userId);
        db.InvalidateAfterCommit(CatalogPart.Diary, userId);
        await transaction.CommitAsync(ct);
        cache.RemoveActiveBookStatistic(userId);
        return true;
    }
}
