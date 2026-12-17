using System;
using System.Collections.Generic;

namespace BookActivity.Domain.Diary;

public sealed record DiaryEntry(
    Guid ActiveBookId,
    int Number,
    int? PageCount,
    double? DailyFraction,
    DateOnly? Forecast,
    DateOnly? Deadline,
    IReadOnlyList<ReadingPeriod> History);
