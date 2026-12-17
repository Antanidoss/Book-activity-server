using System;

namespace BookActivity.Domain.Diary;

public sealed record DeadlineInput(int Number, DateOnly? Deadline);
