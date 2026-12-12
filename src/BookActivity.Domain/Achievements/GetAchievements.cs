using MediatR;
using System;

namespace BookActivity.Domain.Achievements;

public sealed record GetAchievements(Guid UserId) : IRequest<ProfileAchievements>;
