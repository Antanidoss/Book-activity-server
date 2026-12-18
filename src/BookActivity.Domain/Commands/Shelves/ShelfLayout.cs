using System;
using System.Collections.Generic;
using System.Linq;

namespace BookActivity.Domain.Commands.Shelves;

public sealed record ShelfLayout(ShelfSummary[] Shelves, string[] Order)
{
    private static readonly string[] DefaultOrder = ["Reading", "Finished", "Want to read"];

    public static string[] ResolveOrder(string[] saved, IEnumerable<Guid> shelfIds)
    {
        var keys = DefaultOrder.Concat(shelfIds.Select(id => id.ToString())).ToArray();
        return (saved ?? []).Intersect(keys).Union(keys).ToArray();
    }
}
