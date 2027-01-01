using System;

namespace BookActivity.Domain.Models;

public sealed class Story
{
    public const int MaxTitleLength = 22;

    public Guid Id
    {
        get; init;
    }

    public string Title
    {
        get; set;
    }

    public int Theme
    {
        get; set;
    }

    public int Target
    {
        get; set;
    }

    public DateTime? StartsAt
    {
        get; set;
    }

    public DateTime? EndsAt
    {
        get; set;
    }

    public string SlidesJson
    {
        get; set;
    }

    public int SlideCount
    {
        get; set;
    }

    public int Version
    {
        get; set;
    }
}
