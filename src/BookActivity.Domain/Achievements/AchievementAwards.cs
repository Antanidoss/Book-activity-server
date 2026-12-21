using BookActivity.Domain.Diary;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Achievements;

public static class AchievementAwards
{
    internal static Task LockAsync(IDbContext db, Guid userId, CancellationToken ct) =>
        db.AcquireLockAsync($"achievements:{userId}", ct);

    // Keep the qualifying action and the award in the same transaction, including the command's domain events.
    internal static async Task SaveActivityAsync(IDbContext db, Guid userId, string activity, CancellationToken ct)
    {
        await using var transaction = db.Database.CurrentTransaction == null
            ? await db.Database.BeginTransactionAsync(ct) : null;
        await db.SaveCommandChangesAsync(ct);
        if (activity == AchievementCatalog.Finished)
            await GoalHistory.CheckAsync(db, userId, GoalCompletion.Books, DateTime.UtcNow, ct);

        await RefreshAsync(db, userId, activity, ct);
        if (transaction != null)
            await transaction.CommitAsync(ct);
    }

    // Bulk imports write activity directly. Reconcile their users inside the import transaction.
    public static Task ReconcileImportedUserAsync(IDbContext db, Guid userId, CancellationToken ct = default) =>
        RefreshAsync(db, userId, null, ct);

    public static Task AwardStreakAsync(IDbContext db, Guid userId, int record, CancellationToken ct) =>
        record < AchievementCatalog.Streaks[0].Threshold
            ? Task.CompletedTask
            : RefreshAsync(db, userId, AchievementCatalog.Streak, ct, record);

    internal static async Task<AchievementProfile> RefreshAsync(IDbContext db, Guid userId, string activity,
        CancellationToken ct, int? record = null)
    {
        await LockAsync(db, userId, ct);
        var existing = await db.AchievementProfiles.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == userId, ct);
        var profile = existing ?? new AchievementProfile { UserId = userId };
        var previousHistory = profile.ContributionIds;
        var counts = await AchievementCounts.UpdateAsync(db, profile, existing == null ? null : activity, record, ct);

        var earned = profile.EarnedIds.ToHashSet(StringComparer.Ordinal);
        var awards = AchievementCatalog.All.Where(r => counts.GetValueOrDefault(r.Metric) >= r.Threshold)
            .Select(r => r.Id).Where(earned.Add).ToArray();
        profile.EarnedIds = profile.EarnedIds.Concat(awards).ToArray();

        if (existing == null)
        {
            db.AchievementProfiles.Add(profile);
            await db.SaveChangesAsync(ct);
            db.Entry(profile).State = EntityState.Detached;
        }
        else if (awards.Length != 0 || previousHistory != profile.ContributionIds)
        {
            await db.AchievementProfiles.Where(p => p.UserId == userId).ExecuteUpdateAsync(set => set
                .SetProperty(p => p.EarnedIds, profile.EarnedIds)
                .SetProperty(p => p.ContributionIds, profile.ContributionIds), ct);
        }

        return profile;
    }
}
