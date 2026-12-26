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

    private static async Task<Dictionary<string, int>> LoadTitlesAsync(BookActivityContext db, List<OpenLibraryBook> candidates,
        CancellationToken ct)
    {
        var requested = candidates.Select(b => b.Title).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var keys = requested.Select(BookActivityContext.CatalogKey).Distinct().ToArray();
        var possible = db.Books.Where(b => keys.Contains(EF.Property<string>(b, "TitleKey"))).Select(b => b.Title);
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
        var names = incoming.Select(a => BookActivityContext.CatalogKey(a.FirstName + " " + a.Surname))
            .Distinct().ToArray();
        return await db.Authors.Where(a => keys.Contains(a.OpenLibraryAuthorKey) ||
            names.Contains(EF.Property<string>(a, "NameKey")) ||
            names.Contains(EF.Property<string>(a, "OriginalNameKey"))).ToListAsync(ct);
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
