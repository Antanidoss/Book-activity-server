using FluentValidation;

namespace BookActivity.Domain.Commands.AuthorCommands.AddAuthor
{
    public sealed class AddAuthorCommandValidation : AbstractValidator<AddAuthorCommand>
    {
        public AddAuthorCommandValidation()
        {
            RuleFor(command => command)
                .Must(command => ValidName(command.FirstName) && ValidName(command.Surname))
                .OverridePropertyName(nameof(AddAuthorCommand.FirstName))
                .WithMessage("Author first name and surname must be non-empty and at most 50 characters.")
                .WithErrorCode(AddAuthorCommand.InvalidNameErrorCode.ToString());
        }

        private static bool ValidName(string value) =>
            !string.IsNullOrWhiteSpace(value) && value.Length <= 50 && !value.Contains('\0');
    }
}
