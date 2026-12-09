using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Initialization;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Api;

public sealed class OpenLibraryWorker(IServiceScopeFactory scopes, IConfiguration configuration,
    ILogger<OpenLibraryWorker> logger, IHttpClientFactory clients, IHostEnvironment environment) : BackgroundService
{
    private const int DefaultIntervalDays = 30;
    private const int DefaultBookLimit = 100;
    private const int MaxBookLimit = 10_000;
    private const int DiscoveryPagesPerAttempt = 5;
    private const int RefreshBatchSize = 50;
    private static readonly TimeSpan PollInterval = TimeSpan.FromHours(1);
    internal static readonly TimeSpan AttemptTimeout = TimeSpan.FromMinutes(10);
    private readonly DateTime? developmentStartup = environment.IsDevelopment() ? DateTime.UtcNow : null;
    private bool hasAcquiredLease;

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
                logger.LogError(error, "Open Library search import failed and will be retried");
            }

            await Task.Delay(PollInterval, stoppingToken);
        }
    }

    public async Task RunAsync(CancellationToken stoppingToken)
    {
        var days = configuration.GetValue("OpenLibrary:IntervalDays", DefaultIntervalDays);
        var limit = configuration.GetValue("OpenLibrary:BooksPerRun", DefaultBookLimit);
        if (days < 1 || limit is < 1 or > MaxBookLimit)
            throw new InvalidOperationException($"OpenLibrary interval must be positive and book limit must be between 1 and {MaxBookLimit}.");

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        deadline.CancelAfter(AttemptTimeout);
        var ct = deadline.Token;
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
        var completedSince = DateTime.UtcNow.AddDays(-days);
        if (developmentStartup > completedSince)
            completedSince = developmentStartup.Value;

        var startNewBatch = developmentStartup.HasValue && !hasAcquiredLease;
        var lease = await OpenLibraryLease.AcquireAsync(db, completedSince, startNewBatch, ct);
        if (lease == null)
            return;

        hasAcquiredLease = true;
        DateTime? retryAt = null;
        try
        {
            using var http = clients.CreateClient(nameof(OpenLibrarySearch));
            http.DefaultRequestHeaders.UserAgent.ParseAdd("BookActivity/1.0");
            if (configuration["OpenLibrary:ContactEmail"] is { Length: > 0 } contact)
                http.DefaultRequestHeaders.UserAgent.ParseAdd($"({contact})");
            using var translationHttp = clients.CreateClient(nameof(OpenLibraryTranslation));
            var translator = new OpenLibraryTranslation(translationHttp, configuration["OpenLibrary:TranslationUrl"], logger);
            await ImportAsync(db, new OpenLibrarySearch(http), translator, lease.Value, limit, ct);
        }
        catch (OpenLibraryRetryException error)
        {
            retryAt = error.RetryAt;
            logger.LogWarning("Open Library asked to retry after {RetryAt}", retryAt);
        }
        finally
        {
            await OpenLibraryLease.ReleaseAsync(db, lease.Value, retryAt);
        }
    }

    private async Task ImportAsync(BookActivityContext db, OpenLibrarySearch search, OpenLibraryTranslation translator,
        Guid lease, int limit, CancellationToken ct)
    {
        var state = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync(s => s.Id == OpenLibraryLease.StateId, ct);
        var refresh = await db.OpenLibraryRecords.AsNoTracking()
            .OrderBy(r => r.LastCheckedAt.HasValue).ThenBy(r => r.LastCheckedAt).ThenBy(r => r.WorkKey).Take(RefreshBatchSize).ToListAsync(ct);
        var updates = await search.RefreshAsync(refresh, ct);
        await translator.FillAsync(db, updates, ct);
        var placeholder = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Images", "catalog-placeholder.png"), ct);

        for (var pageNumber = 0; pageNumber < DiscoveryPagesPerAttempt; pageNumber++)
        {
            var page = state.PendingCount < limit ? await search.DiscoverAsync(state.SearchOffset, ct) : null;
            if (page != null)
                await translator.FillAsync(db, page.Books, ct);

            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            await db.AcquireLockAsync(OpenLibraryLease.LockName, ct);
            await db.AcquireLockAsync(Category.CreationLock, ct);
            state = await db.OpenLibraryImportStates.SingleAsync(s => s.Id == OpenLibraryLease.StateId, ct);
            if (state.LeaseId != lease || state.LeaseUntil <= DateTime.UtcNow)
                throw new InvalidOperationException("Open Library import lease expired.");

            if (pageNumber == 0 && refresh.Count > 0)
            {
                await OpenLibraryCatalogImporter.ImportPageAsync(db, updates, placeholder, 0, ct);
                var checkedKeys = refresh.Select(r => r.WorkKey).ToArray();
                await db.OpenLibraryRecords.Where(r => checkedKeys.Contains(r.WorkKey))
                    .ExecuteUpdateAsync(set => set.SetProperty(r => r.LastCheckedAt, DateTime.UtcNow), ct);
                await db.SaveChangesAsync(ct);
            }

            var exhausted = false;
            if (page != null)
            {
                var (added, consumed) = await OpenLibraryCatalogImporter.ImportPageAsync(db, page.Books, placeholder,
                    limit - state.PendingCount, ct);
                state.PendingCount += added;
                state.SearchOffset += consumed;
                exhausted = page.Books.Length == 0 || state.SearchOffset >= page.NumFound;
                if (exhausted)
                    state.SearchOffset = 0;
            }

            var cycleCount = state.PendingCount;
            var complete = cycleCount >= limit || exhausted;
            if (complete)
            {
                state.LastSuccess = DateTime.UtcNow;
                state.PendingCount = 0;
            }

            state.NextAttempt = null;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            if (complete)
            {
                logger.LogInformation("Open Library import finished with {Count} new books", cycleCount);
                break;
            }
        }
    }
}
