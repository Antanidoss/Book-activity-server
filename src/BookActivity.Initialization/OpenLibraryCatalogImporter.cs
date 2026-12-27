using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Initialization;

public static class OpenLibraryCatalogImporter
{
    public const string LegacyMissingDescription = "Описание отсутствует.";
    public const string MissingDescription = "Описание на русском пока отсутствует.";

    public static bool IsMissingDescription(string text) =>
        text is MissingDescription or LegacyMissingDescription;

    public static async Task<(int Added, int Consumed)> ImportPageAsync(BookActivityContext db,
        IReadOnlyList<OpenLibraryBook?> page, byte[] placeholder, int newBookLimit, CancellationToken ct,
        bool insertOnly = false)
    {
        var candidates = page.OfType<OpenLibraryBook>().ToList();
        if (candidates.Count == 0)
        {
            return (0, page.Count);
        }

        var linkedBooks = await LoadLinkedBooksAsync(db, candidates, ct);
        var linkedEditions = linkedBooks.Values.Select(item => item.Record.EditionKey).ToHashSet();
        var lookup = await OpenLibraryCatalogLookup.LoadAsync(db, candidates, newBookLimit > 0, ct);
        var categories = new OpenLibraryCategories(db, await db.Categories.OrderBy(c => c.Id).ToListAsync(ct));

        var consumed = 0;
        var added = 0;
        foreach (var candidate in page)
        {
            consumed++;
            if (candidate == null)
            {
                continue;
            }

            if (linkedBooks.TryGetValue(candidate.WorkKey, out var existing))
            {
                if (!insertOnly && TryLinkEdition(existing.Record, candidate.EditionKey, linkedEditions))
                {
                    RefreshBook(existing.Book, existing.Record, candidate, lookup, placeholder);
                    categories.Refresh(existing.Book, existing.Record, candidate.Categories);
                }

                continue;
            }

            if (newBookLimit == 0 || linkedEditions.Contains(candidate.EditionKey) || lookup.ContainsTitle(candidate.Title))
            {
                continue;
            }

            var bookAuthors = lookup.MatchOrAddAuthors(candidate.Authors);
            if (bookAuthors.Count == 0)
            {
                continue;
            }

            var (imported, link) = CreateBook(candidate, bookAuthors, categories, placeholder);
            db.Books.Add(imported);
            db.OpenLibraryRecords.Add(link);
            linkedBooks.Add(link.WorkKey, (imported, link));
            linkedEditions.Add(link.EditionKey);
            lookup.AddTitle(candidate.Title);
            added++;
            if (added == newBookLimit)
            {
                break;
            }
        }

        return (added, consumed);
    }

    private static Task<Dictionary<string, (Book Book, OpenLibraryRecord Record)>> LoadLinkedBooksAsync(
        BookActivityContext db, List<OpenLibraryBook> candidates, CancellationToken ct)
    {
        var workKeys = candidates.Select(b => b.WorkKey).ToArray();
        var editionKeys = candidates.Select(b => b.EditionKey).ToArray();
        var matches = from record in db.OpenLibraryRecords
                      join book in db.Books.Include(b => b.BookCategories) on record.BookId equals book.Id
                      where workKeys.Contains(record.WorkKey) || editionKeys.Contains(record.EditionKey)
                      select new
                      {
                          Book = book,
                          Record = record
                      };

        return matches.ToDictionaryAsync(item => item.Record.WorkKey, item => (item.Book, item.Record), ct);
    }

    private static bool TryLinkEdition(OpenLibraryRecord record, string editionKey, HashSet<string> linkedEditions)
    {
        if (record.EditionKey != null)
        {
            return record.EditionKey == editionKey;
        }

        if (!linkedEditions.Add(editionKey))
        {
            return false;
        }

        record.EditionKey = editionKey;
        return true;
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

    private static void RefreshBook(Book book, OpenLibraryRecord record, OpenLibraryBook source,
        OpenLibraryCatalogLookup lookup, byte[] placeholder)
    {
        if (string.IsNullOrWhiteSpace(book.Isbn))
        {
            book.Isbn = source.Isbn;
        }

        if (record.SourceTitle != source.Title && lookup.TryRename(book, source.Title))
        {
            record.SourceTitle = source.Title;
        }

        RefreshDescription(book, record, source);

        if (record.CoverId != source.CoverId)
        {
            book.OpenLibraryCoverId = source.CoverId;
            book.ImageData = placeholder;
            record.CoverId = source.CoverId;
        }
    }

    private static void RefreshDescription(Book book, OpenLibraryRecord record, OpenLibraryBook source)
    {
        if (source.Description != null)
        {
            if (record.SourceDescription == source.Description && record.TranslationOriginal == source.ForeignDescription)
            {
                return;
            }

            book.Description = source.Description;
            book.IsDescriptionMachineTranslated = source.ForeignDescription != null;
            record.SourceDescription = source.Description;
            record.TranslationOriginal = source.ForeignDescription;
            return;
        }

        var canReplace = book.Description == record.SourceDescription || IsMissingDescription(book.Description);
        if (canReplace && (record.SourceDescription == LegacyMissingDescription ||
                           !OpenLibraryBook.HasRussianDescription(record.SourceDescription)))
        {
            book.Description = MissingDescription;
            book.IsDescriptionMachineTranslated = false;
        }
    }
}
