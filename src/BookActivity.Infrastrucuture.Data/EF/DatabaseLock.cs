using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Infrastructure.Data.EF;

internal static class DatabaseLock
{
    public static Task AcquireAsync(BookActivityContext db, int key, CancellationToken cancellationToken) =>
        AcquireAsync(db, key.ToString(System.Globalization.CultureInfo.InvariantCulture), cancellationToken);

    public static Task AcquireAsync(BookActivityContext db, string key, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
}
