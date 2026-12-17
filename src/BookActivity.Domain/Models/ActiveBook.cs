using BookActivity.Domain.Core;
using System;
using System.Collections.Generic;

namespace BookActivity.Domain.Models
{
    public sealed class ActiveBook : BaseEntity
    {
        public int ReadingNumber { get; set; } = 1;

        public double ReadingFraction
        {
            get; set;
        }
        public int? PaperPageCount
        {
            get; set;
        }

        public bool ProgressRestorePending
        {
            get; set;
        }
        public Book Book
        {
            get; private set;
        }
        public Guid BookId
        {
            get; private set;
        }
        public AppUser User
        {
            get; private set;
        }
        public Guid UserId
        {
            get; private set;
        }
        public ICollection<BookNote> BookNotes
        {
            get; set;
        }

        public ActiveBook(Guid bookId, Guid userId)
        {
            BookId = bookId;
            UserId = userId;
        }

        //private, parameterless constructor used by EF Core
        private ActiveBook()
        {
        }

        public ActiveBook(Guid activeBookId)
        {
            Id = activeBookId;
        }
    }
}
