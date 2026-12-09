using System.Text;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Initialization;

public static class OpenLibraryCatalogImporter
{
    private const string LegacyMissingDescription = "Описание отсутствует.";
    private const string MissingDescription = "Описание на русском пока отсутствует.";

    public static bool IsMissingDescription(string text) =>
        text is MissingDescription or LegacyMissingDescription;

    public static bool CanUpdateDescription(bool editedByAdmin, string current, string previous) =>
        !editedByAdmin && (current == previous || IsMissingDescription(current));

    public static async Task<(int Added, int Consumed)> ImportPageAsync(BookActivityContext db,
        IReadOnlyList<OpenLibraryBook?> page, byte[] placeholder, int newBookLimit, CancellationToken ct)
    {
        var candidates = page.OfType<OpenLibraryBook>().ToList();
        var workKeys = candidates.Select(b => b.WorkKey).ToArray();
        var editionKeys = candidates.Select(b => b.EditionKey).ToArray();
        var records = await db.OpenLibraryRecords
            .Where(r => workKeys.Contains(r.WorkKey) || editionKeys.Contains(r.EditionKey))
            .ToDictionaryAsync(r => r.WorkKey, ct);
        var linkedEditions = records.Values.Select(r => r.EditionKey).ToHashSet();
        var titles = await LoadTitlesAsync(db, candidates, ct);
        var authors = newBookLimit > 0 ? await LoadAuthorsAsync(db, candidates, ct) : [];
        var categories = new OpenLibraryCategories(db, await db.Categories.OrderBy(c => c.Id).ToListAsync(ct));
        var bookIds = records.Values.Select(r => r.BookId).ToArray();
        var books = await db.Books.Where(b => bookIds.Contains(b.Id))
            .Include(b => b.BookCategories).ThenInclude(c => c.Category).ToDictionaryAsync(b => b.Id, ct);

        var consumed = 0;
        var added = 0;
        foreach (var candidate in page)
        {
            consumed++;
            if (candidate == null)
                continue;

            if (records.TryGetValue(candidate.WorkKey, out var record))
            {
                if (record.EditionKey == candidate.EditionKey || (record.EditionKey == null && linkedEditions.Add(candidate.EditionKey)))
                {
                    var book = books[record.BookId];
                    Update(book, record, candidate, titles);
                    categories.Refresh(book, record, candidate.Categories);
                }

                continue;
            }

            if (newBookLimit == 0 || linkedEditions.Contains(candidate.EditionKey) || titles.Contains(candidate.Title))
                continue;

            var bookAuthors = ResolveAuthors(candidate.Authors, authors);
            if (bookAuthors.Count == 0)
                continue;

            foreach (var author in bookAuthors.Where(a => db.Entry(a).State == EntityState.Detached))
            {
                authors.Add(author);
                db.Authors.Add(author);
            }

            var description = candidate.Description ?? MissingDescription;
            var categoryLinks = categories.CreateLinks(candidate.Categories);
            var imported = new Book(candidate.Title, description, placeholder,
                bookAuthors.Select(a => new BookAuthor(a)), categoryLinks)
            {
                OpenLibraryCoverId = candidate.CoverId,
                Isbn = candidate.Isbn,
                IsDescriptionMachineTranslated = candidate.Description != null && candidate.ForeignDescription != null
            };
            var link = new OpenLibraryRecord
            {
                BookId = imported.Id,
                WorkKey = candidate.WorkKey,
                LastCheckedAt = DateTime.UtcNow,
                EditionKey = candidate.EditionKey,
                SourceTitle = candidate.Title,
                SourceCategoryIds = categoryLinks.Select(c => c.CategoryId).Order().ToArray(),
                SourceDescription = description,
                TranslationOriginal = candidate.Description == null ? null : candidate.ForeignDescription,
                CoverId = candidate.CoverId
            };
            books.Add(imported.Id, imported);
            db.Books.Add(imported);
            db.OpenLibraryRecords.Add(link);
            records.Add(link.WorkKey, link);
            linkedEditions.Add(link.EditionKey);
            titles.Add(candidate.Title);
            added++;
            if (added == newBookLimit)
                break;
        }

        return (added, consumed);
    }

    // PostgreSQL counts Unicode scalars; SQL Server collations may count UTF-16 code units.
    // Equal strings under OrdinalIgnoreCase have the same length under either convention.
    private static int[] DatabaseLengths(IEnumerable<string> values) => values
        .SelectMany(text => new[] { text.Length, text.EnumerateRunes().Count() }).Distinct().ToArray();

    private static async Task<HashSet<string>> LoadTitlesAsync(BookActivityContext db, List<OpenLibraryBook> candidates,
        CancellationToken ct)
    {
        var requested = candidates.Select(b => b.Title).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var lengths = DatabaseLengths(requested);
        var possible = db.Books.Where(b => lengths.Contains(b.Title.Length)).Select(b => b.Title);
        var matches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await foreach (var title in possible.AsAsyncEnumerable().WithCancellation(ct))
            if (requested.Contains(title))
                matches.Add(title);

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
        var possible = db.Authors.Where(a => firstLengths.Contains(a.FirstName.Length) && lastLengths.Contains(a.Surname.Length))
            .Select(a => new { a.Id, a.FirstName, a.Surname });

        var ids = new List<Guid>();
        await foreach (var author in possible.AsAsyncEnumerable().WithCancellation(ct))
            if (surnames[author.Surname].Contains(author.FirstName, StringComparer.OrdinalIgnoreCase))
                ids.Add(author.Id);

        return await db.Authors.Where(a => keys.Contains(a.OpenLibraryAuthorKey) || ids.Contains(a.Id)).ToListAsync(ct);
    }

    private static List<Author> ResolveAuthors(IReadOnlyList<Author> incoming, List<Author> existing)
    {
        var result = new List<Author>();
        foreach (var author in incoming.DistinctBy(a => a.OpenLibraryAuthorKey))
        {
            var linked = existing.FirstOrDefault(a => a.OpenLibraryAuthorKey == author.OpenLibraryAuthorKey);
            if (linked == null && existing.Concat(result).Any(a =>
                string.Equals(a.FirstName, author.FirstName, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(a.Surname, author.Surname, StringComparison.OrdinalIgnoreCase)))
                return [];

            result.Add(linked ?? author);
        }

        return result;
    }

    private static void Update(Book book, OpenLibraryRecord record, OpenLibraryBook source, HashSet<string> titles)
    {
        record.EditionKey ??= source.EditionKey;
        if (string.IsNullOrWhiteSpace(book.Isbn))
            book.Isbn = source.Isbn;
        if (!book.TitleEditedByAdmin && book.Title == record.SourceTitle &&
            (string.Equals(book.Title, source.Title, StringComparison.OrdinalIgnoreCase) || !titles.Contains(source.Title)))
        {
            titles.Remove(book.Title);
            book.Title = source.Title;
            record.SourceTitle = source.Title;
            titles.Add(book.Title);
        }

        var canUpdateDescription = CanUpdateDescription(book.DescriptionEditedByAdmin, book.Description, record.SourceDescription);
        if (source.Description != null)
        {
            if (canUpdateDescription)
            {
                book.Description = source.Description;
                book.IsDescriptionMachineTranslated = source.ForeignDescription != null;
            }

            record.SourceDescription = source.Description;
            record.TranslationOriginal = source.ForeignDescription;
        }
        else if (canUpdateDescription && (record.SourceDescription == LegacyMissingDescription ||
            !OpenLibraryBook.HasRussianDescription(record.SourceDescription)))
        {
            book.Description = MissingDescription;
            book.IsDescriptionMachineTranslated = false;
        }

        record.CoverId = source.CoverId;
        if (!book.CoverEditedByAdmin)
            book.OpenLibraryCoverId = source.CoverId;
    }
}
