using System;
using System.Collections.Generic;
using BookActivity.Domain.Core;

namespace BookActivity.Domain.Models;

public sealed class Post : BaseEntity
{
    public ICollection<PostBook> Books { get; set; } = new List<PostBook>();
    public Guid UserId
    {
        get; set;
    }
    public AppUser User
    {
        get; set;
    }
    public string Content
    {
        get; set;
    }
    public Guid? BookId
    {
        get; set;
    }
    public Book Book
    {
        get; set;
    }
}
