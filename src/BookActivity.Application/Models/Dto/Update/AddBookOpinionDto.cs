using System;
using BookActivity.Domain.Models;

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

        public float? Grade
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
            {
                return "Book is required.";
            }

            if (Grade is null && string.IsNullOrWhiteSpace(Description))
            {
                return "A grade or review text is required.";
            }

            if (Grade is float grade && (!float.IsFinite(grade) || grade < 0 || grade > 5))
            {
                return "Grade must be between 0 and 5.";
            }

            if (Description?.Length > BookOpinion.MaxDescriptionLength)
            {
                return BookOpinion.DescriptionTooLong;
            }

            return string.Empty;
        }
    }
}
