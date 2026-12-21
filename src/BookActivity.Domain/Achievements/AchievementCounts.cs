using BookActivity.Domain.Diary;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using static BookActivity.Domain.Achievements.AchievementCatalog;

namespace BookActivity.Domain.Achievements;

internal static class AchievementCounts
{
    private const string GenrePrefix = "genre:";

    private static readonly Dictionary<string, AchievementRule> Highest = All
        .Where(rule => rule.Metric is not (Streak or DailyGoal))
        .GroupBy(r => r.Metric).ToDictionary(g => g.Key, g => g.MaxBy(r => r.Threshold));
    private static readonly int MaxThreshold = Highest.Values.Max(r => r.Threshold);

    private static bool IsCurrentCount(string metric) => metric is Wanted or Following
        or LikedPosts or LikedReviews or LikedQuotes or LikedComments;

    public static bool HasCheckedStreak(AchievementProfile profile)
    {
        using var history = JsonDocument.Parse(profile.ContributionIds);

        return history.RootElement.TryGetProperty(Streak, out _);
    }

    public static async Task<Dictionary<string, int>> UpdateAsync(IDbContext db, AchievementProfile profile,
        string activity, int? record, CancellationToken ct)
    {
        var history = JsonSerializer.Deserialize<Dictionary<string, HashSet<Guid>>>(profile.ContributionIds);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var changed = false;
        if (activity is null or Streak)
        {
            counts[Streak] = record ?? await ReadingDays.RecordAsync(db, profile.UserId, ct);
            // An empty set marks the one-time backfill even for readers below the first threshold.
            changed = history.TryAdd(Streak, []);
        }

        if (activity is null or DailyGoal)
        {
            counts[DailyGoal] = await db.GoalCompletions.CountAsync(c =>
                c.UserId == profile.UserId && c.Kind == GoalCompletion.Minutes, ct);
        }

        var current = activity is Streak or DailyGoal
            ? []
            : await db.ReadAchievementContributionsAsync(profile.UserId, activity, MaxThreshold, ct);
        var groups = current.GroupBy(row => row.Metric.StartsWith(GenrePrefix, StringComparison.Ordinal)
            ? GenreMetric(row.Metric[GenrePrefix.Length..]) : row.Metric);
        foreach (var group in groups.Where(g => g.Key != null))
        {
            var highest = Highest[group.Key];
            if (profile.EarnedIds.Contains(highest.Id))
                continue;

            if (IsCurrentCount(group.Key))
            {
                counts[group.Key] = group.Count();
                continue;
            }

            if (!history.TryGetValue(group.Key, out var ids))
                history[group.Key] = ids = new HashSet<Guid>();

            foreach (var row in group)
            {
                changed |= ids.Add(row.TargetId);
                if (ids.Count == highest.Threshold)
                    break;
            }

            counts[group.Key] = ids.Count;
            if (ids.Count == highest.Threshold)
                history.Remove(group.Key);
        }

        if (changed)
            profile.ContributionIds = JsonSerializer.Serialize(history);
        return counts;
    }
}
