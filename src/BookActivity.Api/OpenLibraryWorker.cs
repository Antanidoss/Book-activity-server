using System.IO.Compression;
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
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync("open-library-import", ct);
        var state = await db.OpenLibraryImportStates.SingleOrDefaultAsync(x => x.Id == 1, ct);
        if (state != null && state.LastSuccess.AddDays(days) > DateTime.UtcNow)
            return;

        var known = await db.OpenLibraryRecords.AsNoTracking().ToListAsync(ct);
        // shortcut: skipped works are not retried automatically, add expiry when source corrections must be revisited.
        var excluded = (await db.OpenLibrarySkippedWorks.AsNoTracking().Select(x => x.WorkKey).ToListAsync(ct))
            .Concat(known.Select(x => x.WorkKey)).ToHashSet(StringComparer.Ordinal);
        using var http = clients.CreateClient();
        http.Timeout = Timeout.InfiniteTimeSpan;
        http.DefaultRequestHeaders.UserAgent.ParseAdd("BookActivity/1.0");
        var contact = configuration["OpenLibrary:ContactEmail"];
        if (!string.IsNullOrWhiteSpace(contact))
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"({contact})");
        var editions = await ReadDumpAsync(http, "editions", input => OpenLibraryDump.ReadRussianEditionsAsync(
            input, Math.Min(limit * 10, 100000), ct, excluded,
            known.Where(x => x.EditionKey != null).ToDictionary(x => x.EditionKey, x => x.WorkKey)), ct);
        var fetchedWorks = editions.Select(x => x.WorkKey).ToHashSet(StringComparer.Ordinal);
        var all = editions.Where(x => excluded.Contains(x.WorkKey))
            .Concat(known.Where(x => !fetchedWorks.Contains(x.WorkKey))
                .Select(x => new OpenLibraryEdition(x.WorkKey, x.EditionKey ?? "", x.SourceTitle)))
            .Concat(editions.Where(x => !excluded.Contains(x.WorkKey))).ToArray();
        var works = await ReadDumpAsync(http, "works", input => OpenLibraryDump.ReadRecordsAsync(input,
            all.Select(x => x.WorkKey).ToHashSet(StringComparer.Ordinal), ct), ct);
        var authorKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var work in works.Values)
        {
            if (work.ValueKind != JsonValueKind.Object || !work.TryGetProperty("authors", out var authors) ||
                authors.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var item in authors.EnumerateArray())
                if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("author", out var author) &&
                    author.ValueKind == JsonValueKind.Object && author.TryGetProperty("key", out var key) &&
                    key.ValueKind == JsonValueKind.String && key.GetString() is { } value)
                    authorKeys.Add(value);
        }

        var authorRecords = await ReadDumpAsync(http, "authors", input =>
            OpenLibraryDump.ReadRecordsAsync(input, authorKeys, ct), ct);
        var placeholder = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Images", "catalog-placeholder.png"), ct);
        var added = await new OpenLibraryCatalogImporter().ImportAsync(db, all, works, authorRecords, placeholder, ct, limit);
        if (state == null)
            db.OpenLibraryImportStates.Add(new()
            {
                Id = 1,
                LastSuccess = DateTime.UtcNow
            });
        else
            state.LastSuccess = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        logger.LogInformation("Open Library import finished: {Count} books added", added);
    }

    private static async Task<T> ReadDumpAsync<T>(HttpClient http, string type,
        Func<Stream, Task<T>> read, CancellationToken ct)
    {
        using var response = await http.GetAsync($"https://openlibrary.org/data/ol_dump_{type}_latest.txt.gz",
            HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(ct);
        await using var gzip = new GZipStream(input, CompressionMode.Decompress);
        return await read(gzip);
    }
}
