using System;

namespace BookActivity.Domain.Models;

public sealed class PostBook
{
    public Guid PostId
    {
        get; set;
    }
    public Post Post
    {
        get; set;
    }
    public Guid BookId
    {
        get; set;
    }
    public Book Book
    {
        get; set;
    }
}
