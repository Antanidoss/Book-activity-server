using System.Text.Json;

namespace BookActivity.Initialization;

public sealed record OpenLibraryEdition(string WorkKey, string EditionKey, string Title, int? CoverId = null);

public static class OpenLibraryDump
{
    public static string Reconcile(string current, string previousSource, string? nextSource) =>
        current == previousSource && !string.IsNullOrWhiteSpace(nextSource) ? nextSource : current;

    public static async Task<IReadOnlyDictionary<string, JsonElement>> ReadRecordsAsync(
        Stream input, IReadOnlySet<string> keys, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(input, leaveOpen: true);
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        while (result.Count < keys.Count)
        {
            var line = await reader.ReadLineAsync(cancellationToken);
            if (line == null)
                break;
            var columns = line.Split('\t', 5);
            if (columns.Length != 5 || !keys.Contains(columns[1]))
                continue;
            using var document = JsonDocument.Parse(columns[4]);
            result[columns[1]] = document.RootElement.Clone();
        }

        return result;
    }

    public static async Task<IReadOnlyList<OpenLibraryEdition>> ReadRussianEditionsAsync(
        Stream input, int limit, CancellationToken cancellationToken, IReadOnlySet<string>? excludedWorks = null,
        IReadOnlyDictionary<string, string>? knownEditions = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        using var reader = new StreamReader(input, leaveOpen: true);
        var result = new List<OpenLibraryEdition>();
        var works = new HashSet<string>(StringComparer.Ordinal);
        var pending = knownEditions == null ? new Dictionary<string, string>() : new Dictionary<string, string>(knownEditions);
        var newCount = 0;
        while (newCount < limit || pending.Count > 0)
        {
            var line = await reader.ReadLineAsync(cancellationToken);
            if (line == null)
                break;
            var columns = line.Split('\t', 5);
            if (columns.Length != 5 || columns[0] != "/type/edition" ||
                columns[1].Length > 64 || !columns[1].StartsWith("/books/OL", StringComparison.Ordinal))
                continue;

            using var document = JsonDocument.Parse(columns[4]);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("languages", out var languages) || languages.ValueKind != JsonValueKind.Array ||
                !languages.EnumerateArray().Any(l => l.ValueKind == JsonValueKind.Object &&
                    l.TryGetProperty("key", out var key) && key.ValueKind == JsonValueKind.String &&
                    key.GetString() == "/languages/rus") ||
                !root.TryGetProperty("works", out var workItems) || workItems.ValueKind != JsonValueKind.Array ||
                !root.TryGetProperty("title", out var titleElement) || titleElement.ValueKind != JsonValueKind.String)
                continue;

            var title = titleElement.GetString();
            var work = workItems.EnumerateArray().FirstOrDefault();
            if (string.IsNullOrWhiteSpace(title) || !title.Any(c => c is >= '\u0400' and <= '\u052f') ||
                work.ValueKind != JsonValueKind.Object ||
                !work.TryGetProperty("key", out var workKey) || workKey.ValueKind != JsonValueKind.String)
                continue;
            var keyValue = workKey.GetString();
            if (string.IsNullOrWhiteSpace(keyValue) || keyValue.Length > 64 ||
                !keyValue.StartsWith("/works/OL", StringComparison.Ordinal))
                continue;
            var isExisting = pending.TryGetValue(columns[1], out var expectedWork) && expectedWork == keyValue;
            if (!isExisting && (newCount >= limit || excludedWorks?.Contains(keyValue) == true || !works.Add(keyValue)))
                continue;
            int? coverId = null;
            if (root.TryGetProperty("covers", out var covers) && covers.ValueKind == JsonValueKind.Array)
                foreach (var cover in covers.EnumerateArray())
                    if (cover.ValueKind == JsonValueKind.Number && cover.TryGetInt32(out var id) && id > 0)
                    {
                        coverId = id;
                        break;
                    }

            result.Add(new OpenLibraryEdition(keyValue, columns[1], title, coverId));
            if (isExisting)
                pending.Remove(columns[1]);
            else
                newCount++;
        }

        return result;
    }
}
