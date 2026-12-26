using Hangfire;
using MediatR;

namespace BookActivity.Api.Dna;

public sealed class DnaWorker(ISender sender, IConfiguration configuration)
{
    internal const string QueueName = "dna";

    internal static int DailyLimit(IConfiguration configuration)
    {
        if (!int.TryParse(configuration["OpenAI:DailyLimit"] ?? "500", out var limit) || limit < 0)
        {
            Serilog.Log.Warning("Invalid OpenAI daily limit. Book analysis disabled.");
            return 0;
        }

        return string.IsNullOrWhiteSpace(configuration["OpenAI:ApiKey"]) ? 0 : limit;
    }

    [Queue(QueueName)]
    [AutomaticRetry(Attempts = 0)]
    public async Task ExecuteAsync(CancellationToken ct)
    {
        var limit = DailyLimit(configuration);
        if (limit == 0)
        {
            return;
        }

        try
        {
            await sender.Send(new AnalyzeBook(limit), ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Hangfire persists exception messages, so keep provider response data out of them.
            throw new InvalidOperationException(
                $"Book analysis failed ({ex.GetType().Name}, HTTP {(ex as HttpRequestException)?.StatusCode}).");
        }
    }
}
