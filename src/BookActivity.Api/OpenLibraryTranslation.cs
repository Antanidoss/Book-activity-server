using System.Text.Json;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Initialization;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Api;

internal sealed class OpenLibraryTranslation(HttpClient http, string endpoint, ILogger logger)
{
    private const string Label = "Машинный перевод\n\n";
    private readonly Uri address = GetAddress(endpoint, logger);
    private readonly Dictionary<string, string> translated = new(StringComparer.Ordinal);
    // Leave the rest of the import lease available to save books and advance the search cursor.
    private readonly DateTime deadline = DateTime.UtcNow + OpenLibraryWorker.AttemptTimeout / 2;
    private bool unavailable;

    private static Uri GetAddress(string url, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Host.Length > 0)
            return uri;

        logger.LogWarning("Invalid Open Library translation URL; skipping translation for this import");
        return null;
    }

    public async Task FillAsync(BookActivityContext db, IEnumerable<OpenLibraryBook> books, CancellationToken ct)
    {
        if (address == null)
            return;

        var candidates = books.OfType<OpenLibraryBook>()
            .Where(b => b.Description == null && b.ForeignDescription != null).ToList();
        if (candidates.Count == 0)
            return;

        var keys = candidates.Select(b => b.WorkKey).ToArray();
        var existing = await (from record in db.OpenLibraryRecords.AsNoTracking()
                              join book in db.Books on record.BookId equals book.Id
                              where keys.Contains(record.WorkKey)
                              select new
                              {
                                  record.WorkKey,
                                  record.EditionKey,
                                  record.SourceDescription,
                                  record.TranslationOriginal,
                                  book.Description,
                                  book.DescriptionEditedByAdmin
                              })
            .ToDictionaryAsync(r => r.WorkKey, ct);

        foreach (var book in candidates)
        {
            var original = book.ForeignDescription;
            if (existing.TryGetValue(book.WorkKey, out var saved))
            {
                if (saved.DescriptionEditedByAdmin || (saved.EditionKey != null && saved.EditionKey != book.EditionKey))
                    continue;
                if (saved.Description != saved.SourceDescription &&
                    !OpenLibraryCatalogImporter.IsMissingDescription(saved.Description))
                    continue;
                if (saved.TranslationOriginal == original)
                {
                    book.Description = saved.SourceDescription;
                    continue;
                }

                if (saved.TranslationOriginal == null && !OpenLibraryCatalogImporter.IsMissingDescription(saved.Description)
                    && OpenLibraryBook.HasRussianDescription(saved.Description))
                    continue;
            }

            if (!translated.TryGetValue(original, out var description) && !unavailable)
            {
                description = await TranslateAsync(original, ct);
                if (description != null)
                    translated[original] = description;
            }

            book.Description = description;
        }
    }

    private async Task<string> TranslateAsync(string original, CancellationToken ct)
    {
        var remaining = deadline - DateTime.UtcNow;
        if (remaining <= TimeSpan.Zero)
            return null;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(remaining);
        try
        {
            using var response = await http.PostAsJsonAsync(address,
                new
                {
                    q = original,
                    source = "auto",
                    target = "ru",
                    format = "text"
                }, timeout.Token);
            if (response.StatusCode == System.Net.HttpStatusCode.BadRequest)
                return null;

            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var body = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);
            if (body.RootElement.ValueKind != JsonValueKind.Object ||
                !body.RootElement.TryGetProperty("translatedText", out var value) || value.ValueKind != JsonValueKind.String)
                return null;

            var text = value.GetString()?.Trim();
            if (!OpenLibraryBook.HasRussianDescription(text) || text.Length + Label.Length > Book.MaxDescriptionLength)
                return null;

            return Label + text;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException ||
                                   (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            unavailable = true;
            logger.LogWarning(ex, "Translation service unavailable during Open Library import");
            return null;
        }
    }
}
