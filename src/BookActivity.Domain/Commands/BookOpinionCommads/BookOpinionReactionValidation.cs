using System;
using FluentValidation;

namespace BookActivity.Domain.Commands.BookOpinionCommads;

public sealed class BookOpinionReactionValidation : AbstractValidator<(Guid BookId, Guid AuthorId, Guid UserId)>
{
    public BookOpinionReactionValidation()
    {
        RuleFor(value => value).Custom((value, context) =>
        {
            if (value.BookId == Guid.Empty || value.AuthorId == Guid.Empty || value.UserId == Guid.Empty)
                context.AddFailure("", "Book, review author and user are required.");
        });
    }
}
