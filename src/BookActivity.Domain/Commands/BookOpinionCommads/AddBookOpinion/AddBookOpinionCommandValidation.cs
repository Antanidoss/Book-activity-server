using System;
using FluentValidation;

namespace BookActivity.Domain.Commands.BookOpinionCommads.AddBookOpinion;

public sealed class AddBookOpinionCommandValidation : AbstractValidator<AddBookOpinionCommand>
{
    public AddBookOpinionCommandValidation()
    {
        RuleFor(command => command.BookId).Custom((bookId, context) =>
        {
            if (bookId == Guid.Empty || context.InstanceToValidate.UserId == Guid.Empty)
                context.AddFailure("", "Book and user are required.");
        });
        RuleFor(command => command.Grade).Custom((grade, context) =>
        {
            if (!float.IsFinite(grade) || grade < Models.BookOpinion.GradeMin || grade > Models.BookOpinion.GradeMax)
                context.AddFailure(nameof(AddBookOpinionCommand.Grade), "Grade must be between 0 and 5.");
        });

        RuleFor(command => command.Descriptions)
            .MaximumLength(Models.BookOpinion.MaxDescriptionLength)
            .WithMessage(Models.BookOpinion.DescriptionTooLong);
    }
}
