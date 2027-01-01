using FluentValidation;

namespace BookActivity.Domain.Diary;

public sealed class PrepareReadingStoryValidation : AbstractValidator<PrepareReadingStory>
{
    public PrepareReadingStoryValidation()
    {
        RuleFor(x => x.Image).Must(file => file is { Length: > 0 and <= PrepareReadingStory.MaxBytes });
    }
}
