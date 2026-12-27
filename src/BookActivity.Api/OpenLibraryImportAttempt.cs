using System.Data;
using System.Net;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Initialization;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Api;

internal sealed class OpenLibraryImportAttempt(BookActivityContext db, OpenLibrarySearch search,
    OpenLibraryTranslation translator, ILogger logger, bool translateDiscovery = true)
{
    private const int RefreshBatchSize = 50;

    public DateTime? RetryAt
    {
        get; private set;
    }

    public async Task RunAsync(Guid lease, int limit, DateTime? plannedSince, bool continuing, CancellationToken ct)
    {
        var state = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync(s => s.Id == OpenLibraryLease.StateId, ct);
        var refresh = continuing ? [] : await db.OpenLibraryRecords.AsNoTracking()
            .OrderBy(r => r.LastCheckedAt.HasValue).ThenBy(r => r.LastCheckedAt).ThenBy(r => r.WorkKey)
            .Take(RefreshBatchSize).ToListAsync(ct);

        OpenLibraryBook[] updates;
        try
        {
            updates = await search.RefreshAsync(refresh, ct);
        }
        catch (OpenLibraryRetryException error) when (CanResume(error))
        {
            // Leave LastCheckedAt untouched so the next run can retry these records.
            refresh.Clear();
            updates = [];
            await WaitForDiscoveryAsync(error.RetryAt, ct);
        }

        await translator.FillAsync(db, updates, ct);
        var placeholder = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Images", "catalog-placeholder.png"), ct);

        while (true)
        {
            var page = state.PendingCount < limit ? await DiscoverAsync(state, ct) : null;
            if (translateDiscovery && page != null)
            {
                await translator.FillAsync(db, page.Books, ct);
            }

            var candidates = updates.Concat(page?.Books ?? []);
            var names = await OpenLibraryAuthorName.LoadAsync(candidates, search, logger, ct);
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            await db.AcquireLockAsync(OpenLibraryLease.LockName, ct);
            await db.AcquireLockAsync(Category.CreationLock, ct);
            state = await db.OpenLibraryImportStates.SingleAsync(s => s.Id == OpenLibraryLease.StateId, ct);
            if (state.LeaseId != lease || state.LeaseUntil <= DateTime.UtcNow)
            {
                throw new InvalidOperationException("Open Library import lease expired.");
            }

            if (refresh.Count > 0)
            {
                await OpenLibraryCatalogImporter.ImportPageAsync(db, updates, placeholder, 0, ct);
                var checkedKeys = refresh.Select(r => r.WorkKey).ToArray();
                await db.OpenLibraryRecords.Where(r => checkedKeys.Contains(r.WorkKey))
                    .ExecuteUpdateAsync(set => set.SetProperty(r => r.LastCheckedAt, DateTime.UtcNow), ct);
                await db.SaveChangesAsync(ct);
                refresh.Clear();
                updates = [];
            }

            var exhausted = page != null && await ImportDiscoveryPageAsync(state, page, placeholder, limit, ct);
            await OpenLibraryAuthorName.ApplyAsync(db, names, ct);
            var cycleCount = state.PendingCount;
            var complete = cycleCount >= limit || exhausted;
            // A resumed manual cycle must not consume the morning's scheduled batch.
            var startPlannedCycle = state.IsManualCycle == true && state.LastSuccess < plannedSince;
            if (complete)
            {
                if (state.IsManualCycle != true)
                {
                    state.LastSuccess = DateTime.UtcNow;
                }

                state.IsManualCycle = startPlannedCycle ? false : null;
                state.PendingCount = 0;
            }

            state.NextAttempt = null;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            if (complete)
            {
                logger.LogInformation("Open Library import finished with {Count} new books", cycleCount);
                if (!startPlannedCycle)
                {
                    break;
                }
            }
        }
    }

    private async Task<OpenLibrarySearchPage> DiscoverAsync(OpenLibraryImportState state, CancellationToken ct)
    {
        try
        {
            return await search.DiscoverAsync(state, ct);
        }
        catch (OpenLibraryRetryException error) when (CanResume(error))
        {
            await WaitForDiscoveryAsync(error.RetryAt, ct);
            return await search.DiscoverAsync(state, ct);
        }
    }

    private bool CanResume(OpenLibraryRetryException error) =>
        !RetryAt.HasValue && error.StatusCode == HttpStatusCode.ServiceUnavailable &&
        error.RetryAt <= DateTime.UtcNow.AddMinutes(1);

    private async Task WaitForDiscoveryAsync(DateTime retryAt, CancellationToken ct)
    {
        RetryAt = retryAt;
        logger.LogWarning("Open Library returned 503. Resuming discovery at {RetryAt}", retryAt);
        while (DateTime.UtcNow < retryAt)
        {
            var remaining = (retryAt - DateTime.UtcNow).TotalMilliseconds;
            await Task.Delay(Math.Max(1, (int)remaining), ct);
        }
    }

    private async Task<bool> ImportDiscoveryPageAsync(OpenLibraryImportState state, OpenLibrarySearchPage page,
        byte[] placeholder, int limit, CancellationToken ct)
    {
        var (added, consumed) = await OpenLibraryCatalogImporter.ImportPageAsync(db, page.Books, placeholder,
            limit - state.PendingCount, ct);
        state.PendingCount += added;
        state.SearchOffset += consumed;
        state.DiscoveryHead = page.Head;
        if (consumed < page.Books.Length || page.HasMore)
        {
            if (page.Head.HasValue)
            {
                // Replay the boundary timestamp. Several editions can share it, and earlier rows may disappear.
                var next = Math.Min(consumed, page.Created.Length - 1);
                state.DiscoveryBefore = page.Created[next].AddMicroseconds(1);
            }

            return false;
        }

        if (page.Head.HasValue)
        {
            state.DiscoverySince = page.Head;
            state.DiscoveryHead = null;
            state.DiscoveryBefore = null;
        }

        state.SearchOffset = 0;
        return true;
    }
}
