using System.Globalization;
using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BookActivity.Domain.Models;
using BookActivity.Initialization;

namespace BookActivity.Api;

internal sealed class OpenLibrarySearch(HttpClient http, TimeProvider clock)
{
    internal const int PageSize = 100;
    private const string QueryUrl = "https://openlibrary.org/query.json?query=";
    private const string DateFormat = "yyyy-MM-dd'T'HH:mm:ss.ffffff";
    private const string Fields = "key,subject,author_key,author_name,editions,editions.key,editions.title,editions.language,editions.cover_i,editions.isbn";

    // Keep comparison operators literal in the JSON before percent-encoding the query URL.
    private static readonly JsonSerializerOptions QueryOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly TimeSpan RequestSpacing = TimeSpan.FromSeconds(1);
    private DateTime nextRequest;

    public static HttpClient CreateClient(IHttpClientFactory clients, IConfiguration configuration)
    {
        var client = clients.CreateClient(nameof(OpenLibrarySearch));
        client.DefaultRequestHeaders.UserAgent.ParseAdd("BookActivity/1.0");
        if (configuration["OpenLibrary:ContactEmail"] is { Length: > 0 } contact)
        {
            client.DefaultRequestHeaders.UserAgent.ParseAdd($"({contact})");
        }

        return client;
    }

    public async Task<string> FindAuthorAsync(string name, IEnumerable<string> titles, CancellationToken ct)
    {
        static string Quote(string text) => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

        var keys = new HashSet<string>();
        foreach (var title in titles.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var query = $"author:{Quote(name)} AND title:{Quote(title)}";
            var page = await QueryAsync(query, 0, PageSize, ct, "title,author_key,author_name,editions,editions.title");
            if (page.NumFoundExact == false || page.NumFound != page.Docs.Length)
            {
                return null;
            }

            foreach (var doc in page.Docs)
            {
                if (doc == null)
                {
                    return null;
                }

                if (!string.Equals(doc.Title, title, StringComparison.OrdinalIgnoreCase) &&
                    doc.Editions?.Docs?.Any(e =>
                        string.Equals(e?.Title, title, StringComparison.OrdinalIgnoreCase)) != true)
                {
                    continue;
                }

                var authors = doc.ReadAuthors();
                if (authors.Count == 0)
                {
                    return null;
                }

                foreach (var author in authors)
                {
                    var fullName = author.FirstName + " " + author.Surname;
                    if (string.Equals(fullName, name, StringComparison.OrdinalIgnoreCase))
                    {
                        keys.Add(author.OpenLibraryAuthorKey);
                    }
                }
            }

            if (keys.Count > 1)
            {
                return null;
            }
        }

        return keys.SingleOrDefault();
    }

    public async Task<OpenLibrarySearchPage> DiscoverAsync(OpenLibraryImportState state, CancellationToken ct)
    {
        var offset = state.SearchOffset;
        if (state.DiscoverySince is { } since)
        {
            var head = state.DiscoveryHead ?? DateTime.UtcNow;
            head = head.AddTicks(-(head.Ticks % TimeSpan.TicksPerMicrosecond));
            return await ArrivalsAsync(since, head, state.DiscoveryBefore ?? head, ct);
        }

        var page = await QueryAsync("language:rus", offset, PageSize, ct);
        var books = page.Docs.Select(d => d?.ToBook()).ToArray();
        await LoadDescriptionsAsync(books.OfType<OpenLibraryBook>().ToList(), ct);
        return new(books, offset + books.Length < page.NumFound.Value);
    }

    private async Task<OpenLibrarySearchPage> ArrivalsAsync(DateTime since, DateTime head, DateTime before,
        CancellationToken ct)
    {
        // Open Library stores UTC microseconds and supports strict comparisons only.
        var query = new Dictionary<string, object>
        {
            ["type"] = "/type/edition",
            ["languages"] = OpenLibraryEdition.Russian,
            ["created>"] = since.AddMicroseconds(-1).ToString(DateFormat, CultureInfo.InvariantCulture),
            ["created<"] = before.ToString(DateFormat, CultureInfo.InvariantCulture),
            ["sort"] = "-created",
            ["limit"] = PageSize,
            ["*"] = null
        };
        var created = new List<DateTime>();
        var editions = new List<OpenLibraryEdition>();
        var previous = before;
        bool more;
        do
        {
            query["offset"] = editions.Count;
            var rows = await QueryRecordsAsync(query, ct);
            if (rows.Length > PageSize)
            {
                throw new InvalidDataException("Unexpected Open Library edition count.");
            }

            foreach (var row in rows)
            {
                var timestamp = row.Field("created").Field("value");
                if (timestamp.ValueKind != JsonValueKind.String || !timestamp.TryGetDateTime(out var date) ||
                    date < since || date >= before || date > previous || row.Text("key") == null)
                {
                    throw new InvalidDataException("Invalid Open Library creation date or edition order.");
                }

                previous = DateTime.SpecifyKind(date, DateTimeKind.Utc);
                created.Add(previous);
                editions.Add(OpenLibraryEdition.Read(row));
            }

            more = rows.Length == PageSize;
        }
        // If a whole page shares one timestamp, finish that group before saving the cursor.
        while (more && created[0] == created[^1]);

        var workKeys = editions.OfType<OpenLibraryEdition>().Select(e => e.WorkKey).Distinct().ToArray();
        var works = await LoadWorksAsync(workKeys, ct);
        var names = await LoadAuthorNamesAsync(works.Values, ct);
        var books = editions.Select(e => e?.ToBook(works.GetValueOrDefault(e.WorkKey), names)).ToArray();
        return new(books, more, head, created.ToArray());
    }

    private async Task<Dictionary<string, OpenLibraryWork>> LoadWorksAsync(string[] workKeys, CancellationToken ct)
    {
        var works = new Dictionary<string, OpenLibraryWork>();
        foreach (var batch in workKeys.Chunk(PageSize))
        {
            var records = await QueryRecordsAsync(new
            {
                type = "/type/work",
                key = batch,
                authors = (string)null,
                subjects = (string)null,
                description = (string)null,
                limit = batch.Length
            }, ct);
            foreach (var row in records)
            {
                if (OpenLibraryWork.Read(row) is { } work && row.Text("key") is { } key && batch.Contains(key))
                {
                    works[key] = work;
                }
            }
        }

        return works;
    }

    private async Task<Dictionary<string, string>> LoadAuthorNamesAsync(IEnumerable<OpenLibraryWork> works,
        CancellationToken ct)
    {
        var names = new Dictionary<string, string>();
        foreach (var batch in works.SelectMany(w => w.AuthorKeys).Distinct().Chunk(PageSize))
        {
            var authors = await QueryRecordsAsync(new
            {
                type = "/type/author",
                key = batch,
                name = (string)null,
                limit = batch.Length
            }, ct);
            foreach (var row in authors)
            {
                if (row.Text("key") is { } key && batch.Contains(key))
                {
                    names[key] = row.Text("name");
                }
            }
        }

        return names;
    }

    private Task<JsonElement[]> QueryRecordsAsync(object query, CancellationToken ct) =>
        GetAsync<JsonElement[]>(QueryUrl + Uri.EscapeDataString(JsonSerializer.Serialize(query, QueryOptions)), ct);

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
        var editionsByWork = records.ToDictionary(r => r.WorkKey, r => r.EditionKey);
        var books = page.Docs.Where(d => d?.Key != null && editionsByWork.ContainsKey(d.Key))
            .Select(d => d.ToBook(editionsByWork[d.Key])).OfType<OpenLibraryBook>()
            .DistinctBy(b => b.WorkKey).ToList();
        await LoadDescriptionsAsync(books, ct);
        return books.ToArray();
    }

    private async Task<OpenLibrarySearchResponse> QueryAsync(string query, int offset, int limit, CancellationToken ct,
        string fields = Fields)
    {
        var url = $"https://openlibrary.org/search.json?q={Uri.EscapeDataString(query)}&lang=ru" +
            $"&offset={offset}&limit={limit}&fields={fields}";
        var page = await GetAsync<OpenLibrarySearchResponse>(url, ct);
        if (page.Docs == null || page.Start != offset || page.NumFound == null || page.NumFound < 0 || page.Docs.Length > limit ||
            (page.Docs.Length == 0 && offset < page.NumFound))
            throw new InvalidDataException("Incomplete or unexpected Open Library search page.");

        return page;
    }

    private async Task LoadDescriptionsAsync(List<OpenLibraryBook> books, CancellationToken ct)
    {
        await FillDescriptionsAsync(books, "/type/edition", b => b.EditionKey, ct);
        await FillDescriptionsAsync(books.Where(b => b.Description == null).ToList(), "/type/work", b => b.WorkKey, ct);
    }

    private async Task FillDescriptionsAsync(List<OpenLibraryBook> books, string recordType,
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
        var records = await GetAsync<OpenLibraryDescription[]>(QueryUrl + Uri.EscapeDataString(query), ct);
        var descriptions = records.Where(r => r?.Key != null).ToLookup(r => r.Key, r => r.ReadText());
        foreach (var book in books)
        {
            var texts = descriptions[keyOf(book)];
            var russian = texts.FirstOrDefault(OpenLibraryBook.HasRussianDescription);
            if (russian != null)
            {
                book.Description = russian;
                book.ForeignDescription = null;
            }
            else if (texts.FirstOrDefault(text => text != null) is { } foreign)
            {
                book.ForeignDescription = foreign;
            }
        }
    }

    public async Task<Dictionary<string, string>> RussianAuthorNamesAsync(string[] batch, CancellationToken ct,
        Dictionary<string, string> expectedNames = null)
    {
        var names = new Dictionary<string, string>();
        var query = JsonSerializer.Serialize(new
        {
            type = "/type/author",
            key = batch,
            name = (string)null,
            remote_ids = (string)null,
            limit = batch.Length
        });
        var records = await GetAsync<JsonObject[]>(
            QueryUrl + Uri.EscapeDataString(query), ct);
        var ids = new Dictionary<string, string>();
        foreach (var record in records)
        {
            var key = record?["key"]?.ToString();
            var id = (record?["remote_ids"] as JsonObject)?["wikidata"]?.ToString();
            if (batch.Contains(key) && id != null && Regex.IsMatch(id, @"\AQ[1-9][0-9]{0,18}\z") &&
                (expectedNames == null || string.Equals(record["name"]?.ToString(), expectedNames[key],
                    StringComparison.OrdinalIgnoreCase)))
            {
                ids[key] = id;
            }
        }

        if (ids.Count == 0)
        {
            return names;
        }

        var url = "https://www.wikidata.org/w/api.php?action=wbgetentities&format=json&props=labels&languages=ru" +
            "&ids=" + string.Join("%7C", ids.Values.Distinct());
        var response = await http.GetFromJsonAsync<JsonObject>(url, ct);
        if (response?["entities"] is not JsonObject entities)
        {
            throw new InvalidDataException("Wikidata did not return author entities.");
        }

        foreach (var (key, id) in ids)
        {
            if (entities[id] is JsonObject entity && entity["labels"] is JsonObject labels &&
                labels["ru"] is JsonObject russian && russian["value"] is JsonValue value &&
                value.TryGetValue<string>(out var name))
            {
                names[key] = name;
            }
        }

        return names;
    }

    internal DateTime UtcNow => clock.GetUtcNow().UtcDateTime;

    internal async Task WaitUntilAsync(DateTime at, CancellationToken ct)
    {
        var delay = at - UtcNow;
        while (delay > TimeSpan.Zero)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Ceiling(delay.TotalMilliseconds)), clock, ct);
            delay = at - UtcNow;
        }
    }

    private async Task<T> GetAsync<T>(string url, CancellationToken ct) where T : class
    {
        await WaitUntilAsync(nextRequest, ct);
        nextRequest = UtcNow + RequestSpacing;

        using var response = await http.GetAsync(url, ct);
        if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable &&
            response.Headers.RetryAfter is { } retry)
        {
            var retryAt = retry.Date?.UtcDateTime ?? UtcNow + retry.Delta.GetValueOrDefault();
            throw new OpenLibraryRetryException(retryAt, response.StatusCode);
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(ct) ?? throw new InvalidDataException("Empty Open Library response.");
    }
}
