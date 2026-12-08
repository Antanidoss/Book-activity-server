using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Api;

internal static class OpenLibraryLease
{
    public static async Task<Guid?> AcquireAsync(BookActivityContext db, int days, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync("open-library-import", ct);
        var state = await db.OpenLibraryImportStates.SingleOrDefaultAsync(x => x.Id == 1, ct);
        var now = DateTime.UtcNow;
        if (state != null && (state.LeaseUntil > now || state.NextAttempt > now || state.LastSuccess.AddDays(days) > now))
            return null;
        if (state == null)
        {
            state = new()
            {
                Id = 1,
                LastSuccess = DateTime.UnixEpoch
            };
            db.OpenLibraryImportStates.Add(state);
        }

        state.LeaseId = Guid.NewGuid();
        state.LeaseUntil = now.AddHours(7);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return state.LeaseId;
    }

    public static async Task ReleaseAsync(BookActivityContext db, Guid leaseId)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await db.OpenLibraryImportStates.Where(x => x.Id == 1 && x.LeaseId == leaseId)
            .ExecuteUpdateAsync(x => x.SetProperty(s => s.LeaseId, (Guid?)null)
                .SetProperty(s => s.LeaseUntil, (DateTime?)null), timeout.Token);
    }
}
