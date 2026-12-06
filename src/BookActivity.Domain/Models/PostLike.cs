using System;

namespace BookActivity.Domain.Models;

public sealed class PostLike
{
    public Guid PostId
    {
        get; set;
    }
    public Guid UserId
    {
        get; set;
    }
}
