using System;

namespace BookActivity.Domain.Models;

public sealed class FeedView
{
    public Guid UserId
    {
        get; set;
    }
    public string ItemType
    {
        get; set;
    }
    public Guid ItemId
    {
        get; set;
    }
}
