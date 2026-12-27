using System.Globalization;
using BookActivity.Domain.Commands.BookCommands.Validations;
using BookActivity.Infrastructure.Data.EF;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Api;

public sealed class GoogleCoverWorker(BookActivityContext db, IHttpClientFactory clients,
    IConfiguration configuration, JobStorage storage, TimeProvider clock, ILogger<GoogleCoverWorker> logger)
{
    internal const string QueueName = "covers";
    private const string ApiKey = "GoogleBooks:ApiKey";
    private const string Usage = "google-books:usage";
    private const string Day = "day";
    private const string Requests = "requests";
    private const string PauseUntil = "pauseUntil";

    internal static int DailyLimit(IConfiguration configuration) =>
        !string.IsNullOrWhiteSpace(configuration[ApiKey]) &&
        int.TryParse(configuration["GoogleBooks:DailyLimit"] ?? "900", out var limit) && limit > 0 ? limit : 0;

    [Queue(QueueName)]
    [DisableConcurrentExecution(60)]
    [AutomaticRetry(Attempts = 0)]
    public async Task ExecuteAsync(CancellationToken ct)
    {
        var limit = DailyLimit(configuration);
        if (limit == 0)
        {
            return;
        }

        using var connection = storage.GetConnection();
        var now = clock.GetUtcNow().UtcDateTime;
        var day = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var usage = connection.GetAllEntriesFromHash(Usage);
        var requests = usage?.GetValueOrDefault(Day) == day
            ? int.Parse(usage[Requests], CultureInfo.InvariantCulture) : 0;
        if (requests >= limit || (long.TryParse(usage?.GetValueOrDefault(PauseUntil), out var until) &&
            now.Ticks < until))
        {
            return;
        }

        var placeholder = await File.ReadAllBytesAsync(
            Path.Combine(AppContext.BaseDirectory, "Images", "catalog-placeholder.png"), ct);
        var candidates = db.Books.Where(b => b.OpenLibraryCoverId == null &&
            b.Isbn != null && b.Isbn != "" && b.ImageData == placeholder &&
            (b.GoogleCoverRetryAt == null || b.GoogleCoverRetryAt <= now));
        var candidate = await candidates.OrderBy(b => b.GoogleCoverRetryAt ?? b.TimeOfCreation).ThenBy(b => b.Id)
            .Select(b => new { b.Id, b.Isbn, b.GoogleCoverIsbn }).FirstOrDefaultAsync(ct);
        if (candidate == null)
        {
            return;
        }

        var isbn = IsbnValidation.Normalize(candidate.Isbn);
        var target = candidates.Where(b => b.Id == candidate.Id && b.Isbn == candidate.Isbn &&
            b.GoogleCoverIsbn == candidate.GoogleCoverIsbn);
        var retry = now.AddDays(30);
        var available = false;
        if (isbn.Length > 0 && IsbnValidation.IsValid(candidate.Isbn))
        {
            // Reserve before HTTP. Hangfire serializes scheduled and manual runs across replicas.
            connection.SetRangeInHash(Usage, new Dictionary<string, string>
            {
                [Day] = day,
                [Requests] = (requests + 1).ToString(CultureInfo.InvariantCulture)
            });
            try
            {
                using var http = clients.CreateClient(nameof(GoogleCoverWorker));
                available = await GoogleBooksCover.AvailableAsync(http, configuration[ApiKey].Trim(), isbn, ct);
            }
            catch (GoogleBooksPauseException ex)
            {
                var resume = ex.ResumeAt(clock.GetUtcNow().UtcDateTime);
                connection.SetRangeInHash(Usage, new Dictionary<string, string>
                {
                    [PauseUntil] = resume.Ticks.ToString(CultureInfo.InvariantCulture)
                });
                logger.LogWarning("Google Books returned {Status}. Paused until {Resume}", ex.StatusCode, resume);
                await target.ExecuteUpdateAsync(set => set.SetProperty(b => b.GoogleCoverRetryAt, resume), ct);
                return;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or
                TaskCanceledException or System.Text.Json.JsonException or InvalidDataException)
            {
                // Never persist provider response bodies or credentials in Hangfire.
                logger.LogWarning("Google Books request failed ({Error}, HTTP {Status})",
                    ex.GetType().Name, (ex as HttpRequestException)?.StatusCode);
                await target.ExecuteUpdateAsync(set => set.SetProperty(b => b.GoogleCoverRetryAt, now.AddHours(1)), ct);
                return;
            }
        }

        var confirmed = available ? isbn : null;
        if (candidate.GoogleCoverIsbn == confirmed)
        {
            await target.ExecuteUpdateAsync(set => set.SetProperty(b => b.GoogleCoverRetryAt, retry), ct);
            return;
        }

        // Recheck the ISBN and placeholder under a row lock after the network round trip.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var book = await db.Books.FromSql($"SELECT * FROM books WHERE \"Id\" = {candidate.Id} FOR UPDATE")
            .SingleOrDefaultAsync(ct);
        if (book != null && book.Isbn == candidate.Isbn && book.OpenLibraryCoverId == null &&
            book.GoogleCoverIsbn == candidate.GoogleCoverIsbn && book.ImageData.SequenceEqual(placeholder))
        {
            book.GoogleCoverIsbn = confirmed;
            book.GoogleCoverRetryAt = retry;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            logger.LogInformation("Google Books cover for book {BookId}: available={Available}", book.Id, available);
        }
    }
}
