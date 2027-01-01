using FluentValidation;

namespace BookActivity.Domain.Commands.Stories;

internal sealed class RecordStoryEventValidator : AbstractValidator<RecordStoryEvent>
{
    public RecordStoryEventValidator()
    {
        RuleFor(c => c.Progress).NotNull();
    }
}
