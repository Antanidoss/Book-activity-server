using FluentValidation;

namespace BookActivity.Domain.Commands.ReadingTimers;

internal sealed class RecordReaderActivityValidator : AbstractValidator<RecordReaderActivity>
{
    public RecordReaderActivityValidator()
    {
        RuleFor(r => r.SessionId).NotEmpty();
        RuleFor(r => r.FileVersion).NotEmpty();
        RuleFor(r => r.ReadingNumber).GreaterThan(0);
        RuleFor(r => r.Seconds).GreaterThanOrEqualTo(0);
    }
}
