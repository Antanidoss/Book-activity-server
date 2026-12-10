using System;

namespace BookActivity.Domain.Models;

public sealed class PostImage
{
    public Guid PostId
    {
        get; set;
    }

    public int Position
    {
        get; set;
    }

    public byte[] Data
    {
        get; set;
    }

    public string ContentType
    {
        get; set;
    }
}
