using System;

namespace BookActivity.Domain.Commands.BookOpinionCommads.AddBookOpinion
{
    public sealed class AddBookOpinionCommand : Command
    {
        public override bool IsValid()
        {
            ValidationResult = new AddBookOpinionCommandValidation().Validate(this);
            return ValidationResult.IsValid;
        }

        public Guid BookId
        {
            get; set;
        }
        public Guid UserId
        {
            get; set;
        }
        public float Grade
        {
            get; set;
        }
        public string Descriptions
        {
            get; set;
        }
    }
}
