using System;
using BookActivity.Domain.Events.ActiveBookEvent;

namespace BookActivity.Domain.Models;

public sealed class ReadingEvent
{
    public Guid Id
    {
        get; set;
    } = Guid.NewGuid();

    public Guid ActiveBookId
    {
        get; set;
    }

    public Guid UserId
    {
        get; set;
    }

    public Guid BookId
    {
        get; set;
    }

    public DateTime Timestamp
    {
        get; set;
    } = DateTime.UtcNow;

    public double? ProgressDelta
    {
        get; set;
    }

    public int CountPagesRead
    {
        get; set;
    }

    public ReadingEvent()
    {
    }

    public ReadingEvent(UpdateActiveBookEvent value)
    {
        ActiveBookId = value.AggregateId;
        UserId = value.UserId.Value;
        BookId = value.BookId;
        Timestamp = value.Timestamp;
        ProgressDelta = value.ProgressDelta;
        CountPagesRead = value.CountPagesRead;
    }
}
