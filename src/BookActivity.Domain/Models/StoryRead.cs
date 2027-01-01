using System;

namespace BookActivity.Domain.Models;

public sealed class StoryRead
{
    public Guid StoryId
    {
        get; init;
    }

    public Guid UserId
    {
        get; init;
    }

    public StoryProgress Progress
    {
        get; set;
    }
}
