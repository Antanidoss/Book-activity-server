using System;

namespace BookActivity.Application.Models.Dto.Update
{
    public sealed class AddBookOpinionDto : BaseDto
    {
        public Guid BookId
        {
            get; set;
        }

        [System.Text.Json.Serialization.JsonIgnore]
        public Guid UserId
        {
            get; set;
        }
        public float Grade
        {
            get; set;
        }
        public string Description
        {
            get; set;
        }

        public override string Validate()
        {
            if (BookId == Guid.Empty)
                return "Book is required.";
            if (!float.IsFinite(Grade) || Grade < 0 || Grade > 5)
                return "Grade must be between 0 and 5.";
            if (string.IsNullOrWhiteSpace(Description) || Description.Length > 1000)
                return "Review must contain 1 to 1000 characters.";
            return string.Empty;
        }
    }
}
