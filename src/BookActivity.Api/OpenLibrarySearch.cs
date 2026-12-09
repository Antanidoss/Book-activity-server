using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using BookActivity.Domain.Models;
using BookActivity.Initialization;

namespace BookActivity.Api;

internal sealed class OpenLibrarySearch(HttpClient http)
{
    internal const int PageSize = 100;
    private const string Fields = "key,subject,author_key,author_name,editions,editions.key,editions.title,editions.language,editions.cover_i";
    private static readonly TimeSpan RequestSpacing = TimeSpan.FromSeconds(1);
    private DateTime nextRequest;

    public Task<SearchPage> DiscoverAsync(int offset, CancellationToken ct) =>
        QueryAsync("language:rus", offset, PageSize, ct);

    public async Task<OpenLibraryBook[]> RefreshAsync(List<OpenLibraryRecord> records, CancellationToken ct)
    {
        var editions = records.Select(r => r.EditionKey).OfType<string>()
            .Where(k => Regex.IsMatch(k, @"\A/books/OL[0-9]+M\z")).Select(k => k["/books/".Length..]);
        var works = records.Where(r => r.EditionKey == null && Regex.IsMatch(r.WorkKey, @"\A/works/OL[0-9]+W\z"))
            .Select(r => $"\"{r.WorkKey}\"");
        var clauses = new List<string>();
        if (editions.Any())
            clauses.Add($"edition_key:({string.Join(" OR ", editions)})");
        if (works.Any())
            clauses.Add($"key:({string.Join(" OR ", works)})");
        if (clauses.Count == 0)
            return [];

        var page = await QueryAsync($"language:rus AND ({string.Join(" OR ", clauses)})", 0, records.Count, ct);
        var requested = records.Select(r => r.WorkKey).ToHashSet(StringComparer.Ordinal);
        return page.Books.OfType<OpenLibraryBook>().Where(b => requested.Contains(b.WorkKey)).ToArray();
    }

    private async Task<SearchPage> QueryAsync(string query, int offset, int limit, CancellationToken ct)
    {
        var url = $"https://openlibrary.org/search.json?q={Uri.EscapeDataString(query)}&lang=ru" +
            $"&offset={offset}&limit={limit}&fields={Fields}";
        var page = await GetAsync<SearchResponse>(url, ct);
        if (page.Docs == null || page.Start != offset || page.NumFound == null || page.NumFound < 0 || page.Docs.Length > limit)
            throw new InvalidDataException("Incomplete or unexpected Open Library search page.");

        var books = page.Docs.Select(d => d?.ToBook()).ToArray();
        await LoadDescriptionsAsync(books.OfType<OpenLibraryBook>().ToList(), ct);
        return new SearchPage(page.NumFound.Value, books);
    }

    private async Task LoadDescriptionsAsync(List<OpenLibraryBook> books, CancellationToken ct)
    {
        await FillRussianDescriptionsAsync(books, "/type/edition", b => b.EditionKey, ct);
        await FillRussianDescriptionsAsync(books.Where(b => b.Description == null).ToList(), "/type/work", b => b.WorkKey, ct);
    }

    private async Task FillRussianDescriptionsAsync(List<OpenLibraryBook> books, string recordType,
        Func<OpenLibraryBook, string> keyOf, CancellationToken ct)
    {
        if (books.Count == 0)
            return;

        var keys = books.Select(keyOf).Distinct().ToArray();
        var query = JsonSerializer.Serialize(new
        {
            type = recordType,
            key = keys,
            description = (string)null,
            limit = keys.Length
        });
        var records = await GetAsync<OpenLibraryDescription[]>("https://openlibrary.org/query.json?query=" + Uri.EscapeDataString(query), ct);
        var descriptions = records.Where(r => r?.Key != null).ToLookup(r => r.Key, r => r.Description);
        foreach (var book in books)
        {
            var value = descriptions[keyOf(book)].FirstOrDefault();
            if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("value", out var text))
                value = text;
            var description = value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() : null;
            if (description is not { Length: > 0 and <= Book.MaxDescriptionLength } || description.Contains('\0'))
                continue;

            if (OpenLibraryBook.HasRussianDescription(description))
            {
                book.Description = description;
                book.ForeignDescription = null;
            }
            else
                book.ForeignDescription = description;
        }
    }

    private async Task<T> GetAsync<T>(string url, CancellationToken ct) where T : class
    {
        var delay = nextRequest - DateTime.UtcNow;
        if (delay > TimeSpan.Zero)
            await Task.Delay(delay, ct);
        nextRequest = DateTime.UtcNow + RequestSpacing;

        using var response = await http.GetAsync(url, ct);
        if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable &&
            response.Headers.RetryAfter is { } retry)
            throw new OpenLibraryRetryException(retry.Date?.UtcDateTime ?? DateTime.UtcNow + retry.Delta.GetValueOrDefault());

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(ct) ?? throw new InvalidDataException("Empty Open Library response.");
    }

    private sealed record SearchResponse(int? Start, int? NumFound, OpenLibrarySearchDocument[] Docs);

    internal sealed record SearchPage(int NumFound, OpenLibraryBook[] Books);
}

internal sealed class OpenLibraryRetryException(DateTime retryAt) : HttpRequestException("Open Library requested a later retry.")
{
    public DateTime RetryAt { get; } = retryAt;
}
