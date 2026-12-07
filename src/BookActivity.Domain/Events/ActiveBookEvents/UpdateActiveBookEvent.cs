using BookActivity.Domain.Core;
using System;

namespace BookActivity.Domain.Events.ActiveBookEvent
{
    public sealed class UpdateActiveBookEvent : Event
    {
        public Guid BookId
        {
            get; private set;
        }
        public double? ProgressDelta
        {
            get; private set;
        }

        public UpdateActiveBookEvent()
        {
        }

        public UpdateActiveBookEvent(Guid activeBookId, double progressDelta, Guid userId, Guid bookId) : base(userId,
            activeBookId)
        {
            ProgressDelta = progressDelta;
            BookId = bookId;
        }
    }
}
