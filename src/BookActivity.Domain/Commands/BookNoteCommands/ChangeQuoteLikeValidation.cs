using System;
using FluentValidation;
using FluentValidation.Results;

namespace BookActivity.Domain.Commands.BookNoteCommands;

public sealed class ChangeQuoteLikeValidation : AbstractValidator<ChangeQuoteLike>
{
    public ChangeQuoteLikeValidation()
    {
        RuleFor(command => command).Custom((command, context) =>
        {
            if (command.QuoteId == Guid.Empty || command.UserId == Guid.Empty)
                context.AddFailure(new ValidationFailure("", "Quote and user are required."));
        });
    }
}
