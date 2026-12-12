namespace BookActivity.Domain.Achievements;

public sealed record AchievementRule(string Id, string Metric, int Threshold);
