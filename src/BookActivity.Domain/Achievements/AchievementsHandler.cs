using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Achievements;

internal sealed class AchievementsHandler(IDbContext db) :
    IRequestHandler<GetAchievements, ProfileAchievements>, IRequestHandler<SetFeaturedAchievements, ProfileAchievements>
{
    public async Task<ProfileAchievements> Handle(GetAchievements request, CancellationToken ct)
    {
        var profile = await db.AchievementProfiles.AsNoTracking()
            .SingleOrDefaultAsync(p => p.UserId == request.UserId, ct);
        if (profile != null && AchievementCounts.HasCheckedStreak(profile))
        {
            return ToResponse(profile);
        }

        if (profile == null && !await db.Users.AnyAsync(u => u.Id == request.UserId, ct))
        {
            return null;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        profile = await AchievementAwards.RefreshAsync(db, request.UserId, AchievementCatalog.Streak, ct);
        await transaction.CommitAsync(ct);
        return ToResponse(profile);
    }

    public async Task<ProfileAchievements> Handle(SetFeaturedAchievements request, CancellationToken ct)
    {
        var ids = request.Ids;
        if (!(await new SetFeaturedAchievementsValidation().ValidateAsync(request, ct)).IsValid)
            return null;

        if (!await db.Users.AnyAsync(u => u.Id == request.UserId, ct))
            return null;

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var profile = await AchievementAwards.RefreshAsync(db, request.UserId, null, ct);
        if (ids.Except(profile.EarnedIds, StringComparer.Ordinal).Any())
            return null;

        await db.AchievementProfiles.Where(p => p.UserId == request.UserId)
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.FeaturedIds, ids), ct);
        await transaction.CommitAsync(ct);
        profile.FeaturedIds = ids;
        return ToResponse(profile);
    }

    private static ProfileAchievements ToResponse(AchievementProfile profile) =>
        new(profile.EarnedIds, profile.FeaturedIds ?? profile.EarnedIds.Take(SetFeaturedAchievements.Limit).ToArray());
}
