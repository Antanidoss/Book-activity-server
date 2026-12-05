using System;
using FluentValidation;
using FluentValidation.Results;

namespace BookActivity.Domain.Commands.AppUserCommands.SubscribeAppUser;

public sealed class SubscribeAppUserCommandValidation : AbstractValidator<SubscribeAppUserCommand>
{
    public SubscribeAppUserCommandValidation()
    {
        RuleFor(command => command).Custom((command, context) =>
        {
            if (command.UserIdWhoSubscribed == Guid.Empty || command.SubscribedUserId == Guid.Empty ||
                command.UserIdWhoSubscribed == command.SubscribedUserId)
                context.AddFailure(new ValidationFailure("", "Choose another user to follow."));
        });
    }
}
