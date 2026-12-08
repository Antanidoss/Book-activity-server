using System;

namespace BookActivity.Domain.Models;

public sealed class OpenLibraryRecord
{
    public string WorkKey
    {
        get; set;
    }
    public Guid BookId
    {
        get; set;
    }
    public string EditionKey
    {
        get; set;
    }
    public string SourceTitle
    {
        get; set;
    }
    public string SourceDescription
    {
        get; set;
    }
    public int? CoverId
    {
        get; set;
    }
}
