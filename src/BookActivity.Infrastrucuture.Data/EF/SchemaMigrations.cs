using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Infrastructure.Data.EF;

// Versioned additive migrations for databases originally created with EnsureCreated.
public static class SchemaMigrations
{
    public static async Task ApplyAsync(BookActivityContext db, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await DatabaseLock.AcquireAsync(db, 72431002, cancellationToken);
        var provider = db.Database.IsNpgsql() ? "postgresql" : "sqlserver";
        using var stream = typeof(SchemaMigrations).Assembly.GetManifestResourceStream(
            $"BookActivity.Infrastructure.Data.Migrations.001-outbox.{provider}.sql");
        using var reader = new StreamReader(stream);
        await db.Database.ExecuteSqlRawAsync(await reader.ReadToEndAsync(cancellationToken), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
