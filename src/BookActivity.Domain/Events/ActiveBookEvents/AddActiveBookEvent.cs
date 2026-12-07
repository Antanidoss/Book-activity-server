using BookActivity.Domain.Core;
using System;

namespace BookActivity.Domain.Events.ActiveBookEvent
{
    public class AddActiveBookEvent : Event
    {
        public Guid BookId
        {
            get; private set;
        }
        public AddActiveBookEvent(
            Guid activeBookId, Guid bookId, Guid userId)
            : base(userId, activeBookId)
        {
            BookId = bookId;
        }
    }
}
