using MediatR;
using System;

namespace BookActivity.Domain.Achievements;

public sealed record SetFeaturedAchievements(Guid UserId, string[] Ids) : IRequest<ProfileAchievements>
{
    public const int Limit = 4;
}
