using System;
using System.Collections.Generic;
using System.Linq;

namespace BookActivity.Domain.Commands.Shelves;

public sealed record ShelfLayout(ShelfSummary[] Shelves, string[] Order, int AllIndex)
{
    public const string All = "All";
    private static readonly string[] DefaultOrder = ["Reading", "Finished", "Want to read"];

    // Older clients require Order to contain only status and personal shelves.
    public static int ResolveAllIndex(string[] saved, IEnumerable<string> keys) =>
        saved?.Contains(All) == true ? saved.TakeWhile(key => key != All).Intersect(keys).Count() : 0;

    public static string[] ResolveOrder(string[] saved, IEnumerable<Guid> shelfIds)
    {
        var keys = DefaultOrder.Concat(shelfIds.Select(id => id.ToString())).ToArray();
        return (saved ?? []).Intersect(keys).Union(keys).ToArray();
    }
}
