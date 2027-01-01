using System.Net;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;
using Hangfire;
using Hangfire.Server;

namespace BookActivity.Api;

public sealed class OpenLibraryWorker(IServiceScopeFactory scopes, IConfiguration configuration,
    ILogger<OpenLibraryWorker> logger, IHttpClientFactory clients, IHostEnvironment environment,
    IBackgroundJobClient jobs, TimeProvider clock)
{
    private const int DefaultIntervalDays = 1;
    private const int DefaultBookLimit = 1_000;
    private const int MaxBookLimit = 10_000;
    private static readonly int[] StalledRetryMinutes = [1, 2, 4, 8, 16, 32, 60];
    internal static readonly TimeSpan AttemptTimeout = TimeSpan.FromMinutes(10);
    private readonly DateTime? developmentStartup = environment.IsDevelopment() ? DateTime.UtcNow : null;
    private bool hasAcquiredLease;

    [AutomaticRetry(Attempts = 0)]
    public Task ExecuteAsync(PerformContext context, CancellationToken cancellationToken)
    {
        var manual = context.GetJobParameter<bool>(DashboardImportTrigger.Parameter);
        return RunAsync(cancellationToken, manual ? context.BackgroundJob.Id : null);
    }

    [AutomaticRetry(Attempts = 0)]
    public Task RunAsync(CancellationToken stoppingToken, string manualJobId = null, int? resumeOffset = null) =>
        RunAsync(stoppingToken, manualJobId, resumeOffset, 0);

    [AutomaticRetry(Attempts = 0)]
    public async Task RunAsync(CancellationToken stoppingToken, string manualJobId, int? resumeOffset, int stalledAttempts)
    {
        var days = configuration.GetValue("OpenLibrary:IntervalDays", DefaultIntervalDays);
        var limit = configuration.GetValue("OpenLibrary:BooksPerRun", DefaultBookLimit);
        if (days < 1 || limit is < 1 or > MaxBookLimit)
            throw new InvalidOperationException($"OpenLibrary interval must be positive and book limit must be between 1 and {MaxBookLimit}.");

        using var timeout = new CancellationTokenSource(AttemptTimeout, clock);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, timeout.Token);
        var ct = deadline.Token;
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
        // Count scheduled mornings so a slow import never pushes the next run past its slot.
        var hour = BackgroundJobs.ImportHourUtc;
        var latestMorning = DateTime.UtcNow.AddHours(-hour).Date.AddHours(hour);
        var completedSince = latestMorning.AddDays(1 - days);
        if (developmentStartup > completedSince)
            completedSince = developmentStartup.Value;

        var continuing = resumeOffset.HasValue;
        var startNewBatch = !continuing && developmentStartup.HasValue && !hasAcquiredLease;
        var lease = await OpenLibraryLease.AcquireAsync(db, completedSince, startNewBatch, ct,
            continuing ? null : manualJobId, resumeOffset);
        var useMyMemory = string.Equals(configuration["OpenLibrary:TranslationProvider"], "MyMemory", StringComparison.OrdinalIgnoreCase);
        var refreshOnly = lease == null;
        if (refreshOnly)
        {
            if (continuing || manualJobId != null || !useMyMemory ||
                !await OpenLibraryMissingDescriptions.Pending(db).AnyAsync(ct))
            {
                return;
            }

            lease = await OpenLibraryLease.AcquireAsync(db, null, false, ct);
            if (lease == null)
                return;
        }

        hasAcquiredLease = true;
        int? nextOffset = null;
        var nextStalledAttempts = 0;
        DateTime? retryAt = null;
        OpenLibraryImportAttempt attempt = null;
        OpenLibraryTranslation translator = null;
        try
        {
            var translationPaused = useMyMemory && await db.OpenLibraryImportStates.AnyAsync(
                state => state.Id == OpenLibraryLease.StateId && state.TranslationRetryAt > DateTime.UtcNow, ct);
            if (refreshOnly && translationPaused)
            {
                return;
            }

            using var http = OpenLibrarySearch.CreateClient(clients, configuration);
            using var translationHttp = clients.CreateClient(nameof(OpenLibraryTranslation));
            var search = new OpenLibrarySearch(http, clock);
            var endpoint = configuration["OpenLibrary:TranslationUrl"];
            translator = new OpenLibraryTranslation(translationHttp, translationPaused ? null : endpoint, logger, useMyMemory);
            if (!refreshOnly)
            {
                // Reserve the free quota for books that actually entered the catalog.
                attempt = new OpenLibraryImportAttempt(db, search, translator, logger, translateDiscovery: !useMyMemory);
                await attempt.RunAsync(lease.Value, limit, manualJobId == null ? completedSince : null, continuing, ct);
            }

            if (manualJobId == null && useMyMemory && !translationPaused && !translator.QuotaFinished)
            {
                await OpenLibraryMissingDescriptions.FillAsync(db, search, translator, ct);
            }
        }
        catch (OperationCanceledException error) when (timeout.IsCancellationRequested &&
            !stoppingToken.IsCancellationRequested && !refreshOnly)
        {
            if (attempt?.RetryAt > clock.GetUtcNow().UtcDateTime)
            {
                retryAt = attempt.RetryAt;
            }

            nextOffset = await CommittedOffsetAsync();
            if (nextOffset.HasValue && nextOffset == resumeOffset)
            {
                throw new TimeoutException($"Open Library continuation made no progress at offset {nextOffset}.", error);
            }
        }
        catch (HttpRequestException error) when (error is OpenLibraryRetryException ||
            error.StatusCode == HttpStatusCode.ServiceUnavailable)
        {
            retryAt = (error as OpenLibraryRetryException)?.RetryAt ?? DateTime.UtcNow.AddMinutes(1);
            if (!refreshOnly && error.StatusCode == HttpStatusCode.ServiceUnavailable)
            {
                nextOffset = await CommittedOffsetAsync();
                if (nextOffset.HasValue && nextOffset == resumeOffset)
                {
                    if (stalledAttempts >= StalledRetryMinutes.Length)
                    {
                        logger.LogError("Open Library exhausted retries at offset {Offset}", nextOffset);
                        throw;
                    }

                    var backoff = DateTime.UtcNow.AddMinutes(StalledRetryMinutes[stalledAttempts]);
                    if (backoff > retryAt)
                    {
                        retryAt = backoff;
                    }

                    nextStalledAttempts = stalledAttempts + 1;
                }
            }

            logger.LogWarning("Open Library returned {StatusCode}. Retry after {RetryAt}", error.StatusCode, retryAt);
        }
        finally
        {
            DateTime? translationRetryAt = translator?.QuotaFinished == true ? DateTime.UtcNow.AddDays(1) : null;
            await OpenLibraryLease.ReleaseAsync(db, lease.Value, retryAt, translationRetryAt);
        }

        if (nextOffset.HasValue)
        {
            // Hangfire stores scheduled timestamps in whole seconds.
            var resumeAt = retryAt?.AddSeconds(1) ?? DateTime.UtcNow;
            jobs.Schedule<OpenLibraryWorker>(
                worker => worker.RunAsync(CancellationToken.None, manualJobId, nextOffset, nextStalledAttempts),
                new DateTimeOffset(resumeAt));
            logger.LogInformation("Queued Open Library continuation at offset {Offset} for {ResumeAt}", nextOffset, resumeAt);
        }

        // A cancelled page can still have uncommitted changes in the tracker.
        Task<int?> CommittedOffsetAsync() => db.OpenLibraryImportStates
            .Where(s => s.LeaseId == lease && s.IsManualCycle != null)
            .Select(s => (int?)s.SearchOffset)
            .SingleOrDefaultAsync(stoppingToken);
    }
}
