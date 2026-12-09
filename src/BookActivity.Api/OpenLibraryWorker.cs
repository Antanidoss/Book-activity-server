using BookActivity.Infrastructure.Data.EF;

namespace BookActivity.Api;

public sealed class OpenLibraryWorker(IServiceScopeFactory scopes, IConfiguration configuration,
    ILogger<OpenLibraryWorker> logger, IHttpClientFactory clients, IHostEnvironment environment) : BackgroundService
{
    private const int DefaultIntervalDays = 30;
    private const int DefaultBookLimit = 100;
    private const int MaxBookLimit = 10_000;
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
            var attempt = new OpenLibraryImportAttempt(db, new OpenLibrarySearch(http), translator, logger);
            await attempt.RunAsync(lease.Value, limit, ct);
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
}
