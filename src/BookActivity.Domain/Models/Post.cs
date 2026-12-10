using System;
using System.Collections.Generic;
using BookActivity.Domain.Core;

namespace BookActivity.Domain.Models;

public sealed class Post : BaseEntity
{
    public const int MaxTitleLength = 200;
    public const int MaxPreviewLength = 500;

    public string Title
    {
        get; set;
    }

    public string Preview
    {
        get; set;
    }

    public byte[] CoverData
    {
        get; set;
    }

    public string CoverContentType
    {
        get; set;
    }

    public ICollection<PostImage> Images { get; set; } = new List<PostImage>();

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
}
