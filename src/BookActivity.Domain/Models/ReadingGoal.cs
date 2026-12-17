using System;

namespace BookActivity.Domain.Models;

public sealed class ReadingGoal
{
    public Guid UserId
    {
        get; set;
    }

    public int? Pages
    {
        get; set;
    }

    public int? Days
    {
        get; set;
    }

    public int? Minutes
    {
        get; set;
    }

    public int? Books
    {
        get; set;
    }

    public string TimeZone
    {
        get; set;
    }
}
