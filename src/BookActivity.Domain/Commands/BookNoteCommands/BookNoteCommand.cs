using System;

namespace BookActivity.Domain.Commands.BookNoteCommands
{
    public abstract class BookNoteCommand : Command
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

        public Guid BookNoteId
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
    }
}
