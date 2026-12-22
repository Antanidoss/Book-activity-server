using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Initialization;

internal sealed class OpenLibraryCatalogLookup(Dictionary<string, int> titleCounts, List<Author> authors)
{
    public static async Task<OpenLibraryCatalogLookup> LoadAsync(BookActivityContext db, List<OpenLibraryBook> candidates,
        bool includeAuthors, CancellationToken ct)
    {
        var titles = await LoadTitlesAsync(db, candidates, ct);
        var authors = includeAuthors ? await LoadAuthorsAsync(db, candidates, ct) : [];
        return new OpenLibraryCatalogLookup(titles, authors);
    }

    public bool ContainsTitle(string title) => titleCounts.GetValueOrDefault(title) > 0;

    public void AddTitle(string title) => titleCounts[title] = titleCounts.GetValueOrDefault(title) + 1;

    public bool TryRename(Book book, string title)
    {
        if (book.Title == title)
        {
            return true;
        }

        var sameTitle = StringComparer.OrdinalIgnoreCase.Equals(book.Title, title);
        if (titleCounts.GetValueOrDefault(title) > (sameTitle ? 1 : 0))
        {
            return false;
        }

        if (titleCounts.TryGetValue(book.Title, out var count))
        {
            titleCounts[book.Title] = count - 1;
        }

        book.Title = title;
        AddTitle(title);
        return true;
    }

    // PostgreSQL counts Unicode scalars.
    // Equal strings under OrdinalIgnoreCase have the same length under either convention.
    private static int[] DatabaseLengths(IEnumerable<string> values) => values
        .SelectMany(text => new[] { text.Length, text.EnumerateRunes().Count() }).Distinct().ToArray();

    private static async Task<Dictionary<string, int>> LoadTitlesAsync(BookActivityContext db, List<OpenLibraryBook> candidates,
        CancellationToken ct)
    {
        var requested = candidates.Select(b => b.Title).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var lengths = DatabaseLengths(requested);
        var possible = db.Books.Where(b => lengths.Contains(b.Title.Length)).Select(b => b.Title);
        var matches = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        await foreach (var title in possible.AsAsyncEnumerable().WithCancellation(ct))
        {
            if (requested.Contains(title))
            {
                matches[title] = matches.GetValueOrDefault(title) + 1;
            }
        }

        return matches;
    }

    private static async Task<List<Author>> LoadAuthorsAsync(BookActivityContext db, List<OpenLibraryBook> candidates,
        CancellationToken ct)
    {
        var incoming = candidates.SelectMany(b => b.Authors).ToList();
        var keys = incoming.Select(a => a.OpenLibraryAuthorKey).ToArray();
        var surnames = incoming.ToLookup(a => a.Surname, a => a.FirstName, StringComparer.OrdinalIgnoreCase);
        var firstLengths = DatabaseLengths(incoming.Select(a => a.FirstName));
        var lastLengths = DatabaseLengths(incoming.Select(a => a.Surname));
        var names = incoming.Select(a => a.FirstName + " " + a.Surname).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var lengths = DatabaseLengths(names);
        var possible = db.Authors.Where(a =>
                (firstLengths.Contains(a.FirstName.Length) && lastLengths.Contains(a.Surname.Length)) ||
                (a.OriginalName != null && lengths.Contains(a.OriginalName.Length)))
            .Select(a => new { a.Id, a.FirstName, a.Surname, a.OriginalName });

        var ids = new List<Guid>();
        await foreach (var author in possible.AsAsyncEnumerable().WithCancellation(ct))
        {
            if (names.Contains(author.OriginalName) ||
                surnames[author.Surname].Contains(author.FirstName, StringComparer.OrdinalIgnoreCase))
            {
                ids.Add(author.Id);
            }
        }

        return await db.Authors.Where(a => keys.Contains(a.OpenLibraryAuthorKey) || ids.Contains(a.Id)).ToListAsync(ct);
    }

    public List<Author> MatchOrAddAuthors(IReadOnlyList<Author> incoming)
    {
        var matched = new List<Author>();
        var newAuthors = new List<Author>();
        foreach (var author in incoming.DistinctBy(a => a.OpenLibraryAuthorKey))
        {
            var linked = authors.FirstOrDefault(a => a.OpenLibraryAuthorKey == author.OpenLibraryAuthorKey);
            if (linked != null)
            {
                matched.Add(linked);
                continue;
            }

            var fullName = author.FirstName + " " + author.Surname;
            if (authors.Concat(newAuthors).Any(a =>
                string.Equals(a.OriginalName, fullName, StringComparison.OrdinalIgnoreCase) ||
                (string.Equals(a.FirstName, author.FirstName, StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(a.Surname, author.Surname, StringComparison.OrdinalIgnoreCase))))
            {
                return [];
            }

            matched.Add(author);
            newAuthors.Add(author);
        }

        authors.AddRange(newAuthors);
        return matched;
    }
}
