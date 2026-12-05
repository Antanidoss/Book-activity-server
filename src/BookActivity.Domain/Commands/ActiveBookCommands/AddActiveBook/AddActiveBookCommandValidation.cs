using FluentValidation;
using BookActivity.Domain.Commands.ActiveBookCommands.Validations;

namespace BookActivity.Domain.Commands.ActiveBookCommands.AddActiveBook
{
    public sealed class AddActiveBookCommandValidation : ActiveBookValidation<AddActiveBookCommand>
    {
        public AddActiveBookCommandValidation()
        {
            ValidateNumberPagesRead();
            ValidateBookId();
            RuleFor(a => a.NumberPagesRead).Must((a,
                read) => a.TotalNumberPages.HasValue ? read <= a.TotalNumberPages.Value : read == 0);
            ValidateTotalNumberPages();
            ValidateUserId();
        }
    }
}