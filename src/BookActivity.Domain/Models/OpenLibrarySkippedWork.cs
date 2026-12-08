namespace BookActivity.Domain.Models;

public sealed class OpenLibrarySkippedWork
{
    public string WorkKey
    {
        get; set;
    }
    public System.DateTime? RetryAfter
    {
        get; set;
    }
}
