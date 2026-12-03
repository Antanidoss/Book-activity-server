using System;

namespace BookActivity.Domain.Commands.BookOpinionCommads.AddBookOpinion
{
    public sealed class AddBookOpinionCommand : Command
    {
        public override bool IsValid()
        {
            ValidationResult = new();
            if (BookId == Guid.Empty || UserId == Guid.Empty)
                ValidationResult.Errors.Add(new("", "Book and user are required."));
            if (!float.IsFinite(Grade) || Grade < Models.BookOpinion.GradeMin || Grade > Models.BookOpinion.GradeMax)
                ValidationResult.Errors.Add(new(nameof(Grade), "Grade must be between 0 and 5."));
            if (string.IsNullOrWhiteSpace(Descriptions) || Descriptions.Length > 1000)
                ValidationResult.Errors.Add(new(nameof(Descriptions), "Review must contain 1 to 1000 characters."));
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
