using System;
using System.Collections.Generic;

namespace BookActivity.Domain.Diary;

public sealed record DiarySummary(
    GoalsInput Goals,
    DateOnly Today,
    int Pages,
    long Minutes,
    int Days,
    int Books,
    int Streak,
    int Record,
    bool ReadToday,
    int TotalBooks,
    int TotalReadings,
    long TotalSeconds,
    int SessionCount,
    double? PagesPerHour,
    IReadOnlyList<DiaryEntry> Entries,
    IReadOnlyList<CompletedGoal> GoalHistory,
    double? BooksPerHour);
