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
    public Guid? LeaseId
    {
        get; set;
    }
    public DateTime? LeaseUntil
    {
        get; set;
    }
    public int SearchOffset
    {
        get; set;
    }

    public int PendingCount
    {
        get; set;
    }
    public DateTime? NextAttempt
    {
        get; set;
    }
}
