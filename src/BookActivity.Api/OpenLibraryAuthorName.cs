using System.Text.Json;
using System.Text.RegularExpressions;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Initialization;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Api;

internal sealed record OpenLibraryAuthorName(string Original, string FirstName, string Surname)
{
    public static async Task<Dictionary<string, OpenLibraryAuthorName>> LoadAsync(
        IEnumerable<OpenLibraryBook> books, OpenLibrarySearch search, ILogger logger, CancellationToken ct)
    {
        var authors = books.OfType<OpenLibraryBook>().SelectMany(b => b.Authors)
            .Where(a => !Regex.IsMatch(a.FirstName + a.Surname, "[А-Яа-яЁё]"))
            .DistinctBy(a => a.OpenLibraryAuthorKey)
            .ToDictionary(a => a.OpenLibraryAuthorKey, a => a.FirstName + " " + a.Surname);
        var result = new Dictionary<string, OpenLibraryAuthorName>();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            // Wikidata accepts up to 50 IDs per request.
            foreach (var batch in authors.Keys.Chunk(50))
            {
                var names = await search.RussianAuthorNamesAsync(batch, timeout.Token);
                foreach (var (key, name) in names)
                {
                    if (Parse(authors[key], name) is { } parsed)
                    {
                        result.Add(key, parsed);
                    }
                }
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is not OpenLibraryRetryException &&
            ex is HttpRequestException or OperationCanceledException or JsonException
                or InvalidDataException or IOException)
        {
            logger.LogWarning(ex, "Russian author names unavailable, keeping original names");
        }

        return result;
    }

    internal static OpenLibraryAuthorName Parse(string original, string name)
    {
        if (name.Length > 2 * Author.MaxNameLength + 2 || !Regex.IsMatch(name, @"\A[А-Яа-яЁё .,’'‑\-\u00a0]+\z"))
        {
            return null;
        }

        var parts = name.Split(',', StringSplitOptions.TrimEntries);
        var split = name.LastIndexOfAny([' ', '\u00a0']);
        if (parts.Length > 2 || (parts.Length == 1 && split < 0))
        {
            return null;
        }

        var first = parts.Length == 2 ? parts[1] : name[..split].Trim();
        var surname = parts.Length == 2 ? parts[0] : name[(split + 1)..].Trim();
        return first.Length <= Author.MaxNameLength && surname.Length <= Author.MaxNameLength &&
            first.Any(char.IsLetter) && surname.Any(char.IsLetter)
            ? new(original, first, surname)
            : null;
    }

    public static async Task ApplyAsync(BookActivityContext db,
        Dictionary<string, OpenLibraryAuthorName> names, CancellationToken ct,
        Dictionary<Guid, string> targets = null)
    {
        if (names.Count == 0)
        {
            return;
        }

        var keys = names.Keys.ToArray();
        var ids = targets?.Keys.ToArray() ?? [];
        var surnames = names.Values.Select(n => n.Surname.ToLower()).Distinct().ToArray();
        await db.Authors.Where(a => keys.Contains(a.OpenLibraryAuthorKey) || ids.Contains(a.Id) ||
            surnames.Contains(a.Surname.ToLower())).LoadAsync(ct);
        var linked = db.Authors.Local.Select(a => a.OpenLibraryAuthorKey).ToHashSet();
        var taken = db.Authors.Local.Select(a => a.FirstName + " " + a.Surname)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var author in db.Authors.Local)
        {
            var key = author.OpenLibraryAuthorKey;
            if (targets != null)
            {
                if (!targets.TryGetValue(author.Id, out var target) ||
                    (key == null ? linked.Contains(target) : key != target))
                {
                    continue;
                }

                key = target;
            }

            if (key == null)
            {
                continue;
            }

            if (author.OriginalName == null && names.TryGetValue(key, out var name) &&
                author.FirstName + " " + author.Surname == name.Original &&
                taken.Add(name.FirstName + " " + name.Surname))
            {
                author.OriginalName = name.Original;
                author.FirstName = name.FirstName;
                author.Surname = name.Surname;
            }
        }
    }
}
