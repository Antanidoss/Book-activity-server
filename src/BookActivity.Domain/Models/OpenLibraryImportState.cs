using System;

namespace BookActivity.Domain.Models;

public sealed class OpenLibraryImportState
{
    public int Id
    {
        get; set;
    }
    public DateTime LastSuccess
    {
        get; set;
    }
}
