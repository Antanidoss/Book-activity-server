using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Api;

internal static class OpenLibraryLease
{
    internal const int StateId = 1;
    internal const string LockName = "open-library-import";
    private static readonly TimeSpan LeaseGrace = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan ReleaseTimeout = TimeSpan.FromSeconds(30);

    public static async Task<Guid?> AcquireAsync(BookActivityContext db, DateTime? completedSince, bool startNewBatch,
        CancellationToken ct, string manualJobId = null, int? resumeOffset = null)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync(LockName, ct);
        var state = await db.OpenLibraryImportStates.SingleOrDefaultAsync(x => x.Id == StateId, ct);
        var now = DateTime.UtcNow;
        if (state != null && (state.LeaseUntil > now || state.NextAttempt > now))
            return null;

        // A delayed or redelivered continuation must not start a new cycle.
        if (resumeOffset.HasValue && (state?.IsManualCycle == null || state.SearchOffset != resumeOffset))
        {
            return null;
        }

        if (manualJobId != null && await db.Set<OpenLibraryManualRun>().AnyAsync(run => run.JobId == manualJobId, ct))
            return null;

        if (manualJobId == null && state?.IsManualCycle == null && state?.LastSuccess >= completedSince)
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

        if (completedSince.HasValue)
        {
            // Existing rows with a partial batch predate cycle tracking and belong to the planned import.
            state.IsManualCycle ??= manualJobId != null && state.PendingCount == 0;
            if (startNewBatch && state.IsManualCycle == false)
                state.PendingCount = 0;
        }

        if (manualJobId != null)
        {
            // Only a new dashboard trigger carries an ID here. Continuations keep their quota.
            if (state.IsManualCycle == true)
            {
                state.PendingCount = 0;
            }

            // Accept each Hangfire invocation once, including redelivery after the import committed.
            db.Add(new OpenLibraryManualRun { JobId = manualJobId });
        }

        state.LeaseId = Guid.NewGuid();
        state.LeaseUntil = now + OpenLibraryWorker.AttemptTimeout + LeaseGrace;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return state.LeaseId;
    }

    public static async Task ReleaseAsync(BookActivityContext db, Guid leaseId, DateTime? retryAt, DateTime? translationRetryAt)
    {
        using var timeout = new CancellationTokenSource(ReleaseTimeout);
        await db.OpenLibraryImportStates.Where(x => x.Id == StateId && x.LeaseId == leaseId)
            .ExecuteUpdateAsync(x => x.SetProperty(s => s.LeaseId, (Guid?)null)
                .SetProperty(s => s.LeaseUntil, (DateTime?)null)
                .SetProperty(s => s.TranslationRetryAt, s => translationRetryAt ?? s.TranslationRetryAt)
                .SetProperty(s => s.NextAttempt, retryAt), timeout.Token);
    }
}
