using FluentValidation;

namespace BookActivity.Domain.Diary;

public sealed class GetDiaryValidation : AbstractValidator<GetDiary>
{
    public GetDiaryValidation()
    {
        RuleFor(q => q.ActiveBookIds).Must(ids => ids == null || ids.Length <= 40);
        RuleForEach(q => q.ActiveBookIds).NotEmpty();
    }
}
