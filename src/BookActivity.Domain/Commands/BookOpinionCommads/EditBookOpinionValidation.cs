using BookActivity.Domain.Models;
using FluentValidation;

namespace BookActivity.Domain.Commands.BookOpinionCommads;

public sealed class EditBookOpinionValidation : AbstractValidator<EditBookOpinion>
{
    private const string InvalidReview = "4028";

    public EditBookOpinionValidation()
    {
        RuleFor(c => c.Grade)
            .Must(grade => grade is >= BookOpinion.GradeMin and <= BookOpinion.GradeMax)
            .WithErrorCode(InvalidReview);

        RuleFor(c => c.Description)
            .NotEmpty().WithErrorCode(InvalidReview)
            .MaximumLength(BookOpinion.MaxDescriptionLength).WithErrorCode(InvalidReview);
    }
}
