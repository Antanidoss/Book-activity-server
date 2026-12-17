using System;

namespace BookActivity.Domain.Diary;

public sealed record ReadingPeriod(int Number, DateOnly Started, DateOnly? Finished, long Seconds);
