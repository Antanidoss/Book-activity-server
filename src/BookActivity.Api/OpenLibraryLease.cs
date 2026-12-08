using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Api;

internal static class OpenLibraryLease
{
    internal const int StateId = 1;
    internal const string LockName = "open-library-import";
    private static readonly TimeSpan LeaseGrace = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan ReleaseTimeout = TimeSpan.FromSeconds(30);

    public static async Task<Guid?> AcquireAsync(BookActivityContext db, DateTime completedSince, bool startNewBatch, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync(LockName, ct);
        var state = await db.OpenLibraryImportStates.SingleOrDefaultAsync(x => x.Id == StateId, ct);
        var now = DateTime.UtcNow;
        if (state != null && (state.LeaseUntil > now || state.NextAttempt > now || state.LastSuccess > completedSince))
            return null;
        if (state == null)
        {
            state = new()
            {
                Id = StateId,
                LastSuccess = DateTime.UnixEpoch
            };
            db.OpenLibraryImportStates.Add(state);
        }

        if (startNewBatch)
            state.PendingCount = 0;

        state.LeaseId = Guid.NewGuid();
        state.LeaseUntil = now + OpenLibraryWorker.AttemptTimeout + LeaseGrace;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return state.LeaseId;
    }

    public static async Task ReleaseAsync(BookActivityContext db, Guid leaseId, DateTime? retryAt)
    {
        using var timeout = new CancellationTokenSource(ReleaseTimeout);
        await db.OpenLibraryImportStates.Where(x => x.Id == StateId && x.LeaseId == leaseId)
            .ExecuteUpdateAsync(x => x.SetProperty(s => s.LeaseId, (Guid?)null)
                .SetProperty(s => s.LeaseUntil, (DateTime?)null)
                .SetProperty(s => s.NextAttempt, retryAt), timeout.Token);
    }
}
