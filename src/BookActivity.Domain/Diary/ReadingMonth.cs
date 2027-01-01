using System.Collections.Generic;

namespace BookActivity.Domain.Diary;

public sealed record ReadingMonth(
    int Books,
    long Pages,
    bool IncompletePages,
    int Days,
    int Streak,
    IReadOnlyList<string> Titles);
