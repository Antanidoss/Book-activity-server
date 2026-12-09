using System;

namespace BookActivity.Domain.Models;

public sealed class OpenLibraryRecord
{
    public const int MaxKeyLength = 64;

    public DateTime? LastCheckedAt
    {
        get; set;
    }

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
    public string TranslationOriginal
    {
        get; set;
    }

    public Guid[] SourceCategoryIds
    {
        get; set;
    }

    public int? CoverId
    {
        get; set;
    }
}
