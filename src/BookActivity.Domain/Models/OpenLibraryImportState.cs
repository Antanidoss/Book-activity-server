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
    // Null between import cycles, false for a planned cycle, true for a manual cycle.
    public bool? IsManualCycle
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
    // Set only after the offline catalog has been imported successfully.
    public DateTime? DiscoverySince
    {
        get; set;
    }

    // Fixed upper bound across retries and quota-limited cycles.
    public DateTime? DiscoveryHead
    {
        get; set;
    }

    // Exclusive upper bound for the next page, independent of edits to earlier editions.
    public DateTime? DiscoveryBefore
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

    public DateTime? TranslationRetryAt
    {
        get; set;
    }
}
