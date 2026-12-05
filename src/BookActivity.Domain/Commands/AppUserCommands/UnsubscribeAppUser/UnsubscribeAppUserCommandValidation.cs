using System;
using FluentValidation;
using FluentValidation.Results;

namespace BookActivity.Domain.Commands.AppUserCommands.UnsubscribeAppUser;

public sealed class UnsubscribeAppUserCommandValidation : AbstractValidator<UnsubscribeAppUserCommand>
{
    public UnsubscribeAppUserCommandValidation()
    {
        RuleFor(command => command).Custom((command, context) =>
        {
            if (command.UserIdWhoUnsubscribed == Guid.Empty || command.UnsubscribedUserId == Guid.Empty)
                context.AddFailure(new ValidationFailure("", "User IDs are required."));
        });
    }
}
