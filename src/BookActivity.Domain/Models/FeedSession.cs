using System;

namespace BookActivity.Domain.Models;

public sealed class FeedSession
{
    public Guid UserId
    {
        get; set;
    }
    public Guid Id
    {
        get; set;
    }
    public DateTime LastActivity
    {
        get; set;
    }
}
