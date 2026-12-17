using System;

namespace BookActivity.Domain.Models;

public sealed class BookShelfItem
{
    public Guid ShelfId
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
