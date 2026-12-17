using System;

namespace BookActivity.Domain.Models;

public sealed class BookReading
{
    public Guid ActiveBookId
    {
        get; set;
    }

    public int Number
    {
        get; set;
    }

    public DateTime StartedAt
    {
        get; set;
    }

    public DateTime? FinishedAt
    {
        get; set;
    }

    public DateOnly? Deadline
    {
        get; set;
    }
}
