using System;
using FluentValidation;

namespace BookActivity.Domain.Commands.AppUserCommands;

public sealed class SetWantedBookValidation : AbstractValidator<SetWantedBook>
{
    public SetWantedBookValidation()
    {
        RuleFor(command => command.UserId).NotEqual(Guid.Empty);
        RuleFor(command => command.BookId).NotEqual(Guid.Empty);
    }
}
