using FluentValidation;

namespace BookActivity.Domain.Commands.ReaderPosition;

public sealed class ReaderPositionInputValidation : AbstractValidator<UpdateReaderPosition>
{
    public ReaderPositionInputValidation()
    {
        RuleFor(request => request.Input).Must(input => input != null &&
            !string.IsNullOrWhiteSpace(input.Position) && input.Position.Length <= 2048 &&
            double.IsFinite(input.Fraction) && input.Fraction >= 0 && input.Fraction <= 1 && input.Page is not <= 0);
    }
}
