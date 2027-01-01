using FluentValidation;

namespace BookActivity.Domain.Diary;

public sealed class GetReadingMonthValidation : AbstractValidator<GetReadingMonth>
{
    public GetReadingMonthValidation()
    {
        RuleFor(q => q.Month).Must(month => month is { Day: 1, Year: >= 2 and <= 9998 });
    }
}
