using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;
using Hangfire;
using Hangfire.Server;

namespace BookActivity.Api;

public sealed class OpenLibraryWorker(IServiceScopeFactory scopes, IConfiguration configuration,
    ILogger<OpenLibraryWorker> logger, IHttpClientFactory clients, IHostEnvironment environment)
{
    private const int DefaultIntervalDays = 1;
    private const int DefaultBookLimit = 100;
    private const int MaxBookLimit = 10_000;
    internal static readonly TimeSpan AttemptTimeout = TimeSpan.FromMinutes(10);
    private readonly DateTime? developmentStartup = environment.IsDevelopment() ? DateTime.UtcNow : null;
    private bool hasAcquiredLease;

    [AutomaticRetry(Attempts = 0)]
    public Task ExecuteAsync(PerformContext context, CancellationToken cancellationToken)
    {
        var manual = context.GetJobParameter<bool>(DashboardImportTrigger.Parameter);
        return RunAsync(cancellationToken, manual ? context.BackgroundJob.Id : null);
    }

    public async Task RunAsync(CancellationToken stoppingToken, string manualJobId = null)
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
        // Count scheduled mornings so a slow import never pushes the next run past its slot.
        var hour = OpenLibraryJobs.ImportHourUtc;
        var latestMorning = DateTime.UtcNow.AddHours(-hour).Date.AddHours(hour);
        var completedSince = latestMorning.AddDays(1 - days);
        if (developmentStartup > completedSince)
            completedSince = developmentStartup.Value;

        var startNewBatch = developmentStartup.HasValue && !hasAcquiredLease;
        var lease = await OpenLibraryLease.AcquireAsync(db, completedSince, startNewBatch, ct, manualJobId);
        var useMyMemory = string.Equals(configuration["OpenLibrary:TranslationProvider"], "MyMemory", StringComparison.OrdinalIgnoreCase);
        var refreshOnly = lease == null;
        if (refreshOnly)
        {
            if (manualJobId != null || !useMyMemory || !await OpenLibraryMissingDescriptions.Pending(db).AnyAsync(ct))
                return;

            lease = await OpenLibraryLease.AcquireAsync(db, null, false, ct);
            if (lease == null)
                return;
        }

        hasAcquiredLease = true;
        DateTime? retryAt = null;
        OpenLibraryTranslation translator = null;
        try
        {
            var translationPaused = useMyMemory && await db.OpenLibraryImportStates.AnyAsync(
                state => state.Id == OpenLibraryLease.StateId && state.TranslationRetryAt > DateTime.UtcNow, ct);
            if (refreshOnly && translationPaused)
            {
                return;
            }

            using var http = clients.CreateClient(nameof(OpenLibrarySearch));
            http.DefaultRequestHeaders.UserAgent.ParseAdd("BookActivity/1.0");
            if (configuration["OpenLibrary:ContactEmail"] is { Length: > 0 } contact)
                http.DefaultRequestHeaders.UserAgent.ParseAdd($"({contact})");
            using var translationHttp = clients.CreateClient(nameof(OpenLibraryTranslation));
            var search = new OpenLibrarySearch(http);
            var endpoint = configuration["OpenLibrary:TranslationUrl"];
            translator = new OpenLibraryTranslation(translationHttp, translationPaused ? null : endpoint, logger, useMyMemory);
            if (!refreshOnly)
            {
                // Reserve the free quota for books that actually entered the catalog.
                var attempt = new OpenLibraryImportAttempt(db, search, translator, logger, translateDiscovery: !useMyMemory);
                await attempt.RunAsync(lease.Value, limit, manualJobId == null ? completedSince : null, ct);
            }

            if (manualJobId == null && useMyMemory && !translationPaused && !translator.QuotaFinished)
            {
                await OpenLibraryMissingDescriptions.FillAsync(db, search, translator, ct);
            }
        }
        catch (OpenLibraryRetryException error)
        {
            retryAt = error.RetryAt;
            logger.LogWarning("Open Library asked to retry after {RetryAt}", retryAt);
        }
        finally
        {
            DateTime? translationRetryAt = translator?.QuotaFinished == true ? DateTime.UtcNow.AddDays(1) : null;
            await OpenLibraryLease.ReleaseAsync(db, lease.Value, retryAt, translationRetryAt);
        }
    }
}
