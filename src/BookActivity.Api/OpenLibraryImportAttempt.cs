using System.Data;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Initialization;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Api;

internal sealed class OpenLibraryImportAttempt(BookActivityContext db, OpenLibrarySearch search,
    OpenLibraryTranslation translator, ILogger logger, bool translateDiscovery = true)
{
    private const int DiscoveryPagesPerAttempt = 50;
    private const int RefreshBatchSize = 50;

    public async Task RunAsync(Guid lease, int limit, DateTime? plannedSince, CancellationToken ct)
    {
        var state = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync(s => s.Id == OpenLibraryLease.StateId, ct);
        var refresh = await db.OpenLibraryRecords.AsNoTracking()
            .OrderBy(r => r.LastCheckedAt.HasValue).ThenBy(r => r.LastCheckedAt).ThenBy(r => r.WorkKey)
            .Take(RefreshBatchSize).ToListAsync(ct);
        var updates = await search.RefreshAsync(refresh, ct);
        await translator.FillAsync(db, updates, ct);
        var placeholder = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Images", "catalog-placeholder.png"), ct);

        for (var pageNumber = 0; pageNumber < DiscoveryPagesPerAttempt; pageNumber++)
        {
            var page = state.PendingCount < limit ? await search.DiscoverAsync(state.SearchOffset, ct) : null;
            if (translateDiscovery && page != null)
            {
                await translator.FillAsync(db, page.Books, ct);
            }

            var candidates = (pageNumber == 0 ? updates : []).Concat(page?.Books ?? []);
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

            if (pageNumber == 0 && refresh.Count > 0)
            {
                await OpenLibraryCatalogImporter.ImportPageAsync(db, updates, placeholder, 0, ct);
                var checkedKeys = refresh.Select(r => r.WorkKey).ToArray();
                await db.OpenLibraryRecords.Where(r => checkedKeys.Contains(r.WorkKey))
                    .ExecuteUpdateAsync(set => set.SetProperty(r => r.LastCheckedAt, DateTime.UtcNow), ct);
                await db.SaveChangesAsync(ct);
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

    private async Task<bool> ImportDiscoveryPageAsync(OpenLibraryImportState state, OpenLibrarySearchPage page,
        byte[] placeholder, int limit, CancellationToken ct)
    {
        var (added, consumed) = await OpenLibraryCatalogImporter.ImportPageAsync(db, page.Books, placeholder,
            limit - state.PendingCount, ct);
        state.PendingCount += added;
        state.SearchOffset += consumed;
        if (page.Books.Length > 0 && state.SearchOffset < page.NumFound)
        {
            return false;
        }

        state.SearchOffset = 0;
        return true;
    }
}
