namespace BookActivity.Domain.Commands.ActiveBookCommands.AddActiveBook
{
    public class AddActiveBookCommand : ActiveBookCommand
    {
        public int? PaperPageCount
        {
            get; init;
        }

        public int StartingPage
        {
            get; init;
        }

        public bool Completed
        {
            get; set;
        }

        public override bool IsValid()
        {
            ValidationResult = new AddActiveBookCommandValidation().Validate(this);

            return ValidationResult.IsValid;
        }
    }
}