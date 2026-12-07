using FluentValidation;
using System;

namespace BookActivity.Domain.Commands.ActiveBookCommands.Validations
{
    public abstract class ActiveBookValidation<T> : AbstractValidator<T> where T : ActiveBookCommand
    {
        protected void ValidateActiveBookId()
        {
            RuleFor(a => a.Id)
                .NotEqual(Guid.Empty);
        }

        protected void ValidateBookId()
        {
            RuleFor(a => a.BookId)
                .NotEqual(Guid.Empty);
        }

        protected void ValidateUserId()
        {
            RuleFor(a => a.UserId)
                .NotEqual(Guid.Empty);
        }
    }
}
