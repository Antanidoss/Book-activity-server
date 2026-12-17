namespace BookActivity.Domain.Diary;

public sealed record GoalsInput(int? Pages, int? Minutes, int? Days, int? Books, string TimeZone = null);
