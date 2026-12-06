using System;
using BookActivity.Domain.Core;

namespace BookActivity.Domain.Models;

public sealed class PostComment : BaseEntity
{
    public Guid PostId
    {
        get; set;
    }
    public Post Post
    {
        get; set;
    }
    public Guid UserId
    {
        get; set;
    }
    public AppUser User
    {
        get; set;
    }
    public Guid? ParentId
    {
        get; set;
    }
    public PostComment Parent
    {
        get; set;
    }
    public string Text
    {
        get; set;
    }
}
