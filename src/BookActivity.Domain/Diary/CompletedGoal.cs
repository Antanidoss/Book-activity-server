using System;

namespace BookActivity.Domain.Diary;

public sealed record CompletedGoal(string Kind, DateOnly PeriodStart, int Target);
