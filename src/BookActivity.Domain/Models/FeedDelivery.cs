using System;

namespace BookActivity.Domain.Models;

public sealed class FeedDelivery
{
    public Guid UserId
    {
        get; set;
    }
    public Guid SessionId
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
