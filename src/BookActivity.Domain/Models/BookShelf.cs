using System;
using System.Collections.Generic;

namespace BookActivity.Domain.Models;

public sealed class BookShelf
{
    public const int MaxNameLength = 100;

    public Guid Id
    {
        get; set;
    }

    public Guid UserId
    {
        get; set;
    }

    public string Name
    {
        get; set;
    }

    public bool IsPublic
    {
        get; set;
    }

    public DateTime CreatedAt
    {
        get; set;
    }

    public ICollection<BookShelfItem> Items { get; } = new List<BookShelfItem>();
}
