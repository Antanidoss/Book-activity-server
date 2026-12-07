using System;

namespace BookActivity.Domain.Models;

public sealed class PostCommentLike
{
    public Guid CommentId
    {
        get; set;
    }

    public Guid UserId
    {
        get; set;
    }
}
