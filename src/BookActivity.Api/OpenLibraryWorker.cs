using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Initialization;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Api;

public sealed class OpenLibraryWorker(IServiceScopeFactory scopes, IConfiguration configuration,
    ILogger<OpenLibraryWorker> logger, IHttpClientFactory clients) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("OpenLibrary:Enabled", false))
            return;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception error)
            {
                logger.LogError(error, "Open Library import failed; it will be retried");
            }

            await Task.Delay(TimeSpan.FromHours(1), stoppingToken);
        }
    }

    public async Task RunAsync(CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromHours(6));
        ct = deadline.Token;
        var days = configuration.GetValue("OpenLibrary:IntervalDays", 30);
        var limit = configuration.GetValue("OpenLibrary:BooksPerRun", 100);
        if (days < 1 || limit < 1 || limit > 10000)
            throw new InvalidOperationException("OpenLibrary interval and book limit must be positive; limit must not exceed 10000.");

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
        var lease = await OpenLibraryLease.AcquireAsync(db, days, ct);
        if (!lease.HasValue)
            return;
        db.ChangeTracker.Clear();
        try
        {
            var progress = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync(x => x.Id == 1, ct);
            if (progress.PendingCount >= limit)
            {
                await db.OpenLibraryImportStates.Where(x => x.Id == 1 && x.LeaseId == lease)
                    .ExecuteUpdateAsync(x => x.SetProperty(s => s.LastSuccess, DateTime.UtcNow)
                        .SetProperty(s => s.PendingCount, 0), ct);
                return;
            }

            var remaining = limit - progress.PendingCount;
            var connection = db.Database.GetDbConnection();
            var dbIdentity = $"{connection.DataSource}/{connection.Database}";
            var cacheKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dbIdentity)));
            var cacheDirectory = configuration["OpenLibrary:CacheDirectory"] ??
                Path.Combine(Path.GetTempPath(), "BookActivity", "OpenLibrary");
            var known = await db.OpenLibraryRecords.AsNoTracking().ToListAsync(ct);
            var now = DateTime.UtcNow;
            var excluded = (await db.OpenLibrarySkippedWorks.AsNoTracking()
                    .Where(x => x.RetryAfter > now).Select(x => x.WorkKey).ToListAsync(ct))
                .Concat(known.Select(x => x.WorkKey)).ToHashSet(StringComparer.Ordinal);
            using var http = clients.CreateClient();
            http.Timeout = Timeout.InfiniteTimeSpan;
            http.DefaultRequestHeaders.UserAgent.ParseAdd("BookActivity/1.0");
            var contact = configuration["OpenLibrary:ContactEmail"];
            if (!string.IsNullOrWhiteSpace(contact))
                http.DefaultRequestHeaders.UserAgent.ParseAdd($"({contact})");
            var editions = await ReadDumpAsync(http, cacheDirectory, cacheKey, "editions", input => OpenLibraryDump.ReadRussianEditionsAsync(
                input, Math.Min(limit * 10, 100000), ct, excluded,
                known.Where(x => x.EditionKey != null).ToDictionary(x => x.EditionKey, x => x.WorkKey)), ct);
            var fetchedWorks = editions.Select(x => x.WorkKey).ToHashSet(StringComparer.Ordinal);
            var all = editions.Where(x => excluded.Contains(x.WorkKey))
                .Concat(known.Where(x => !fetchedWorks.Contains(x.WorkKey))
                    .Select(x => new OpenLibraryEdition(x.WorkKey, x.EditionKey ?? "", x.SourceTitle)))
                .Concat(editions.Where(x => !excluded.Contains(x.WorkKey))).ToArray();
            var works = await ReadDumpAsync(http, cacheDirectory, cacheKey, "works", input => OpenLibraryDump.ReadRecordsAsync(input,
                all.Select(x => x.WorkKey).ToHashSet(StringComparer.Ordinal), ct), ct);
            var authorKeys = GetAuthorKeys(works.Values);
            var authorRecords = await ReadDumpAsync(http, cacheDirectory, cacheKey, "authors", input =>
                OpenLibraryDump.ReadRecordsAsync(input, authorKeys, ct), ct);
            var placeholder = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Images", "catalog-placeholder.png"), ct);
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.AcquireLockAsync("open-library-import", ct);
            var state = await db.OpenLibraryImportStates.SingleAsync(x => x.Id == 1, ct);
            if (state.LeaseId != lease || state.LeaseUntil <= DateTime.UtcNow)
                throw new InvalidOperationException("Open Library import lease expired.");
            await db.OpenLibrarySkippedWorks.Where(x => x.RetryAfter == null || x.RetryAfter <= now).ExecuteDeleteAsync(ct);
            var added = await new OpenLibraryCatalogImporter().ImportAsync(db, all, works, authorRecords, placeholder, ct, remaining);
            state.PendingCount += added;
            var candidates = editions.Count(x => !excluded.Contains(x.WorkKey));
            var deferred = await db.OpenLibrarySkippedWorks.AnyAsync(x => x.RetryAfter > now, ct);
            if (state.PendingCount >= limit || (candidates < Math.Min(limit * 10, 100000) && !deferred))
            {
                state.LastSuccess = DateTime.UtcNow;
                state.PendingCount = 0;
                state.NextAttempt = null;
            }
            else if (candidates < Math.Min(limit * 10, 100000))
                state.NextAttempt = await db.OpenLibrarySkippedWorks.Where(x => x.RetryAfter > now)
                    .MinAsync(x => x.RetryAfter, ct);
            else
                state.NextAttempt = null;
            state.LeaseId = null;
            state.LeaseUntil = null;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            logger.LogInformation("Open Library import finished: {Count} books added", added);
        }
        finally
        {
            db.ChangeTracker.Clear();
            await OpenLibraryLease.ReleaseAsync(db, lease.Value);
        }
    }

    private static HashSet<string> GetAuthorKeys(IEnumerable<JsonElement> works)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var work in works)
        {
            if (work.ValueKind != JsonValueKind.Object || !work.TryGetProperty("authors", out var authors) ||
                authors.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var item in authors.EnumerateArray())
                if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("author", out var author) &&
                    author.ValueKind == JsonValueKind.Object && author.TryGetProperty("key", out var key) &&
                    key.ValueKind == JsonValueKind.String && key.GetString() is { } value)
                    keys.Add(value);
        }

        return keys;
    }

    private static async Task<T> ReadDumpAsync<T>(HttpClient http, string directory, string cacheKey, string type,
        Func<Stream, Task<T>> read, CancellationToken ct)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"{cacheKey}-{type}.gz.part");
        await OpenLibraryDownload.DownloadAsync(http,
            new Uri($"https://openlibrary.org/data/ol_dump_{type}_latest.txt.gz"), path, ct);
        try
        {
            await using var input = File.OpenRead(path);
            await using var gzip = new GZipStream(input, CompressionMode.Decompress);
            return await read(gzip);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".etag");
        }
    }
}
