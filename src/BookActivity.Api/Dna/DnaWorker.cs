using MediatR;

namespace BookActivity.Api.Dna;

public sealed class DnaWorker(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<DnaWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!int.TryParse(configuration["OpenAI:DailyLimit"] ?? "100", out var limit) || limit < 0)
        {
            logger.LogWarning("Invalid OpenAI daily limit. Book analysis disabled.");
            return;
        }

        if (limit == 0 || string.IsNullOrWhiteSpace(configuration["OpenAI:ApiKey"]))
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = TimeSpan.FromMinutes(10);
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var sender = scope.ServiceProvider.GetRequiredService<ISender>();
                if (await sender.Send(new AnalyzeBook(limit), stoppingToken))
                {
                    delay = TimeSpan.FromSeconds(10);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Book analysis failed ({FailureType}, HTTP {StatusCode})",
                    ex.GetType().Name, (ex as HttpRequestException)?.StatusCode);
            }

            await Task.Delay(delay, stoppingToken);
        }
    }
}
