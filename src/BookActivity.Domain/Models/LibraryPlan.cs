using System;

namespace BookActivity.Domain.Models;

public sealed class LibraryPlan
{
    public Guid UserId
    {
        get; set;
    }
    public Guid BookId
    {
        get; set;
    }
    public DateTime AddedAt
    {
        get; set;
    }
}
