using System.Data;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Initialization;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Api;

public static class OpenLibraryDumpImporter
{
    private const int BatchSize = 1_000;
    private const string AlreadyRunning = "Open Library import is already running.";

    public static async Task<(int Editions, int Candidates, int Added)> ImportAsync(BookActivityContext db,
        string path, DateOnly day, CancellationToken ct)
    {
        using var file = File.OpenRead(path);
        if (await db.OpenLibraryImportStates.AnyAsync(
            state => state.Id == OpenLibraryLease.StateId && state.LeaseUntil > DateTime.UtcNow, ct))
        {
            throw new InvalidOperationException(AlreadyRunning);
        }

        var dump = new OpenLibraryDump(file);
        dump.Read(ct);
        var placeholder = await File.ReadAllBytesAsync(
            Path.Combine(AppContext.BaseDirectory, "Images", "catalog-placeholder.png"), ct);
        var added = 0;
        var processed = 0;
        foreach (var batch in dump.Books().Chunk(BatchSize))
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            await LockAsync(db, ct);
            await db.AcquireLockAsync(Category.CreationLock, ct);
            var result = await OpenLibraryCatalogImporter.ImportPageAsync(db, batch, placeholder, batch.Length, ct,
                insertOnly: true);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            added += result.Added;
            processed += batch.Length;
            Console.WriteLine($"Processed {processed} books, added {added}.");
        }

        if (processed == 0)
        {
            throw new InvalidDataException("No matching works with authors found in the Open Library dump.");
        }

        db.ChangeTracker.Clear();
        await using var checkpoint = await db.Database.BeginTransactionAsync(ct);
        var state = await LockAsync(db, ct);
        if (state == null)
        {
            state = new OpenLibraryImportState { Id = OpenLibraryLease.StateId };
            db.OpenLibraryImportStates.Add(state);
        }

        state.DiscoverySince = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        state.DiscoveryHead = null;
        state.DiscoveryBefore = null;
        state.SearchOffset = 0;
        state.PendingCount = 0;
        state.IsManualCycle = null;
        state.LastSuccess = DateTime.UnixEpoch;
        await db.SaveChangesAsync(ct);
        await checkpoint.CommitAsync(ct);
        return (dump.EditionsScanned, dump.Count, added);
    }

    private static async Task<OpenLibraryImportState> LockAsync(BookActivityContext db, CancellationToken ct)
    {
        await db.AcquireLockAsync(OpenLibraryLease.LockName, ct);
        var state = await db.OpenLibraryImportStates.SingleOrDefaultAsync(s => s.Id == OpenLibraryLease.StateId, ct);
        if (state?.LeaseUntil > DateTime.UtcNow)
        {
            throw new InvalidOperationException(AlreadyRunning);
        }

        return state;
    }
}
