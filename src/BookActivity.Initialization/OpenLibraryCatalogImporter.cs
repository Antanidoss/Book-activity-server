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
        var titles = (await db.Books.Select(b => b.Title).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var authors = await db.Authors.ToListAsync(ct);
        var category = await db.Categories.FirstOrDefaultAsync(c => c.Title == "Книги", ct);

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
                    var book = await db.Books.FindAsync([record.BookId], ct);
                    Update(book!, record, candidate, titles);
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

            if (category == null)
            {
                category = new Category("Книги");
                db.Categories.Add(category);
            }

            var description = candidate.Description ?? MissingDescription;
            var imported = new Book(candidate.Title, description, placeholder,
                bookAuthors.Select(a => new BookAuthor(a)), new BookCategory(category))
            {
                OpenLibraryCoverId = candidate.CoverId
            };
            var link = new OpenLibraryRecord
            {
                BookId = imported.Id,
                WorkKey = candidate.WorkKey,
                LastCheckedAt = DateTime.UtcNow,
                EditionKey = candidate.EditionKey,
                SourceTitle = candidate.Title,
                SourceDescription = description,
                TranslationOriginal = candidate.Description == null ? null : candidate.ForeignDescription,
                CoverId = candidate.CoverId
            };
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
        if (!book.TitleEditedByAdmin && book.Title == record.SourceTitle &&
            (string.Equals(book.Title, source.Title, StringComparison.OrdinalIgnoreCase) || !titles.Contains(source.Title)))
        {
            titles.Remove(book.Title);
            book.Title = source.Title;
            record.SourceTitle = source.Title;
            titles.Add(book.Title);
        }

        var canUpdateDescription = !book.DescriptionEditedByAdmin &&
            (book.Description == record.SourceDescription || book.Description == MissingDescription);
        if (source.Description != null)
        {
            if (canUpdateDescription)
                book.Description = source.Description;
            record.SourceDescription = source.Description;
            record.TranslationOriginal = source.ForeignDescription;
        }
        else if (canUpdateDescription && (record.SourceDescription == LegacyMissingDescription ||
            !OpenLibraryBook.HasRussianDescription(record.SourceDescription)))
            book.Description = MissingDescription;

        if (source.CoverId.HasValue)
        {
            record.CoverId = source.CoverId;
            if (!book.CoverEditedByAdmin)
                book.OpenLibraryCoverId = source.CoverId;
        }
    }
}
