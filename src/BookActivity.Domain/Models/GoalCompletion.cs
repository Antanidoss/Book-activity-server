using System;

namespace BookActivity.Domain.Models;

public sealed class GoalCompletion
{
    public const string Minutes = "minutes";
    public const string Days = "days";
    public const string Books = "books";

    public Guid UserId
    {
        get; init;
    }

    public string Kind
    {
        get; init;
    }

    public DateOnly PeriodStart
    {
        get; init;
    }

    public int Target
    {
        get; init;
    }
}
