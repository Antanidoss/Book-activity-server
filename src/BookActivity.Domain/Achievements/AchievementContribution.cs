using System;

namespace BookActivity.Domain.Achievements;

public sealed record AchievementContribution(string Metric, Guid TargetId);
