using System;
using FluentValidation;
using FluentValidation.Results;

namespace BookActivity.Domain.Commands.BookCommands.UpdateBook;

public sealed class UpdateBookRelationshipsValidation : AbstractValidator<(Guid[] Authors, Guid[] Categories)>
{
    public UpdateBookRelationshipsValidation()
    {
        RuleSet("Authors", () => RuleFor(value => value.Authors).Custom((authors, context) =>
        {
            if (authors != null && authors.Length == 0)
                context.AddFailure(new ValidationFailure(string.Empty, "Select valid authors."));
        }));
        RuleSet("Categories", () => RuleFor(value => value.Categories).Custom((categories, context) =>
        {
            if (categories != null && categories.Length == 0)
                context.AddFailure(new ValidationFailure(string.Empty, "Select valid categories."));
        }));
    }
}
