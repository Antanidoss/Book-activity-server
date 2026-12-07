using BookActivity.Domain.Commands.BookCommands.Validations;
using FluentValidation;
using System;

namespace BookActivity.Domain.Commands.BookCommands.UpdateBook
{
    public sealed class UpdateBookCommandValidation : BookValidation<UpdateBookCommand>
    {
        public UpdateBookCommandValidation()
        {
            ValidationIsbn();
            ValidationBookId();
            ValidationUserId();
            RuleFor(a => a.Title).Must(value => !string.IsNullOrWhiteSpace(value) && value.Length <= 100)
                .When(a => a.Title != null).WithMessage("Title must contain 1 to 100 characters.");
            RuleFor(a => a.Description).Must(value => !string.IsNullOrWhiteSpace(value) && value.Length <= 5000)
                .When(a => a.Description != null).WithMessage("Description must contain 1 to 5000 characters.");
        }

        private void ValidationUserId()
        {
            RuleFor(a => a.UserId)
                .NotEqual(Guid.Empty)
                .WithMessage(ValidationMessageConstants.UserIdСannotBeEmpty);
        }
    }
}
