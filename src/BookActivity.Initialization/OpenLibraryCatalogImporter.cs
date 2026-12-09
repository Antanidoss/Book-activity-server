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
        if (candidates.Count == 0)
        {
            return (0, page.Count);
        }

        var workKeys = candidates.Select(b => b.WorkKey).ToArray();
        var editionKeys = candidates.Select(b => b.EditionKey).ToArray();
        var records = await db.OpenLibraryRecords
            .Where(r => workKeys.Contains(r.WorkKey) || editionKeys.Contains(r.EditionKey))
            .ToDictionaryAsync(r => r.WorkKey, ct);
        var linkedEditions = records.Values.Select(r => r.EditionKey).ToHashSet();
        var lookup = await OpenLibraryCatalogLookup.LoadAsync(db, candidates, newBookLimit > 0, ct);
        var categories = new OpenLibraryCategories(db, await db.Categories.OrderBy(c => c.Id).ToListAsync(ct));
        var bookIds = records.Values.Select(r => r.BookId).ToArray();
        var books = await db.Books.Where(b => bookIds.Contains(b.Id))
            .Include(b => b.BookCategories).ToDictionaryAsync(b => b.Id, ct);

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
                    Update(book, record, candidate, lookup, placeholder);
                    categories.Refresh(book, record, candidate.Categories);
                }

                continue;
            }

            if (newBookLimit == 0 || linkedEditions.Contains(candidate.EditionKey) || lookup.ContainsTitle(candidate.Title))
                continue;

            var bookAuthors = lookup.ResolveAuthors(candidate.Authors);
            if (bookAuthors.Count == 0)
                continue;

            var (imported, link) = CreateBook(candidate, bookAuthors, categories, placeholder);
            books.Add(imported.Id, imported);
            db.Books.Add(imported);
            db.OpenLibraryRecords.Add(link);
            records.Add(link.WorkKey, link);
            linkedEditions.Add(link.EditionKey);
            lookup.AddTitle(candidate.Title);
            added++;
            if (added == newBookLimit)
                break;
        }

        return (added, consumed);
    }

    private static (Book Book, OpenLibraryRecord Record) CreateBook(OpenLibraryBook candidate, List<Author> bookAuthors,
        OpenLibraryCategories categories, byte[] placeholder)
    {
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
        return (imported, link);
    }

    private static void Update(Book book, OpenLibraryRecord record, OpenLibraryBook source,
        OpenLibraryCatalogLookup lookup, byte[] placeholder)
    {
        record.EditionKey ??= source.EditionKey;
        if (string.IsNullOrWhiteSpace(book.Isbn))
            book.Isbn = source.Isbn;

        if (record.SourceTitle != source.Title && lookup.TryRename(book, source.Title))
        {
            record.SourceTitle = source.Title;
        }

        if (source.Description != null)
        {
            if (record.SourceDescription != source.Description || record.TranslationOriginal != source.ForeignDescription)
            {
                book.Description = source.Description;
                book.IsDescriptionMachineTranslated = source.ForeignDescription != null;
            }

            record.SourceDescription = source.Description;
            record.TranslationOriginal = source.ForeignDescription;
        }
        else if ((book.Description == record.SourceDescription || IsMissingDescription(book.Description)) &&
            (record.SourceDescription == LegacyMissingDescription ||
             !OpenLibraryBook.HasRussianDescription(record.SourceDescription)))
        {
            book.Description = MissingDescription;
            book.IsDescriptionMachineTranslated = false;
        }

        if (record.CoverId != source.CoverId)
        {
            book.OpenLibraryCoverId = source.CoverId;
            book.ImageData = placeholder;
            record.CoverId = source.CoverId;
        }
    }
}
