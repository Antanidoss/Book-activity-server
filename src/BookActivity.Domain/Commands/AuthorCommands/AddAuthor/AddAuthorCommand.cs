namespace BookActivity.Domain.Commands.AuthorCommands.AddAuthor
{
    public class AddAuthorCommand : AuthorCommand
    {
        public const int InvalidNameErrorCode = 4004;

        public override bool IsValid()
        {
            ValidationResult = new AddAuthorCommandValidation().Validate(this);

            return ValidationResult.IsValid;
        }
    }
}
