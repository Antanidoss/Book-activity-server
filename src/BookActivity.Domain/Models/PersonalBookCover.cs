using System;

namespace BookActivity.Domain.Models;

public sealed class PersonalBookCover
{
    public const string Path = "api/personal-covers";

    public const string Route = Path + "/{bookId:guid}";

    public Guid UserId
    {
        get; set;
    }

    public Guid BookId
    {
        get; set;
    }

    public Guid Version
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
