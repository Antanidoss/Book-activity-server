using BookActivity.Domain.Core;
using System;
using System.Collections.Generic;

namespace BookActivity.Domain.Models
{
    public sealed class BookNote : BaseEntity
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

        public string Note
        {
            get; set;
        }
        public ActiveBook ActiveBook
        {
            get; private set;
        }
        public Guid ActiveBookId
        {
            get; private set;
        }
        public ICollection<BookNoteLike> Likes
        {
            get; private set;
        }
        public ICollection<BookNoteDislike> Dislikes
        {
            get; private set;
        }

        public BookNote(string note, Guid activeBookId)
        {
            Note = note;
            ActiveBookId = activeBookId;
        }

        //private, parameterless constructor used by EF Core
        private BookNote()
        {
        }
    }
}
