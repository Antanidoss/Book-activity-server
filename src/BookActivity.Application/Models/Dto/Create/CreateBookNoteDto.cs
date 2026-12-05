using System;

namespace BookActivity.Application.Models.Dto.Create
{
    public class CreateBookNoteDto : BaseDto
    {
        public bool IsQuote
        {
            get; set;
        }

        public Guid? QuoteFileVersion
        {
            get; set;
        }

        public string QuoteLocation
        {
            get; set;
        }

        public Guid ActiveBookId
        {
            get; set;
        }
        public string Note
        {
            get; set;
        }

        public override string Validate()
        {
            return string.Empty;
        }
    }
}
