using FluentValidation;
using BookActivity.Domain.Commands.ActiveBookCommands.Validations;

namespace BookActivity.Domain.Commands.ActiveBookCommands.AddActiveBook
{
    public sealed class AddActiveBookCommandValidation : ActiveBookValidation<AddActiveBookCommand>
    {
        public AddActiveBookCommandValidation()
        {
            ValidateBookId();
            ValidateUserId();
            When(command => command.PaperPageCount.HasValue, () =>
            {
                RuleFor(command => command.PaperPageCount).GreaterThan(0);
                RuleFor(command => command.StartingPage)
                    .GreaterThanOrEqualTo(0).LessThanOrEqualTo(command => command.PaperPageCount.Value);
            });
        }
    }
}
