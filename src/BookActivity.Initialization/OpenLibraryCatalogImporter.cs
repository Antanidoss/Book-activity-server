using System.Text.Json;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Initialization;

public sealed class OpenLibraryCatalogImporter
{
    public async Task<int> ImportAsync(BookActivityContext db, IReadOnlyList<OpenLibraryEdition> editions,
        IReadOnlyDictionary<string, JsonElement> works, IReadOnlyDictionary<string, JsonElement> authors,
        byte[] placeholder, CancellationToken ct, int limit = int.MaxValue)
    {
        var records = await db.OpenLibraryRecords.ToDictionaryAsync(x => x.WorkKey, ct);
        var titles = (await db.Books.Select(x => x.Title).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var existingAuthors = await db.Authors.ToListAsync(ct);
        var category = await db.Categories.FirstOrDefaultAsync(x => x.Title == "Книги", ct);
        var count = 0;
        foreach (var edition in editions)
        {
            if (!works.TryGetValue(edition.WorkKey, out var work) || work.ValueKind != JsonValueKind.Object)
            {
                if (!records.ContainsKey(edition.WorkKey))
                    db.OpenLibrarySkippedWorks.Add(new()
                    {
                        WorkKey = edition.WorkKey,
                        RetryAfter = DateTime.UtcNow.AddDays(1)
                    });
                continue;
            }

            var description = Description(work);
            if (records.TryGetValue(edition.WorkKey, out var record))
            {
                var existing = await db.Books.FindAsync(new object[] { record.BookId }, ct);
                if (existing == null)
                    continue;
                if (!existing.TitleEditedByAdmin && existing.Title == record.SourceTitle && edition.Title.Length <= 100 &&
                    (existing.Title == edition.Title || !titles.Contains(edition.Title)))
                {
                    titles.Remove(existing.Title);
                    existing.Title = edition.Title;
                    titles.Add(existing.Title);
                    record.SourceTitle = edition.Title;
                }

                if (!existing.DescriptionEditedByAdmin)
                    existing.Description = OpenLibraryDump.Reconcile(existing.Description, record.SourceDescription, description);
                if (!string.IsNullOrWhiteSpace(description))
                    record.SourceDescription = description;
                if (edition.CoverId.HasValue)
                {
                    if (!existing.CoverEditedByAdmin)
                        existing.OpenLibraryCoverId = edition.CoverId;
                    record.CoverId = edition.CoverId;
                }

                continue;
            }

            if (count >= limit)
                break;
            if (edition.Title.Length > 100 || titles.Contains(edition.Title) ||
                !work.TryGetProperty("authors", out var workAuthors) || workAuthors.ValueKind != JsonValueKind.Array)
            {
                db.OpenLibrarySkippedWorks.Add(new()
                {
                    WorkKey = edition.WorkKey,
                    RetryAfter = DateTime.UtcNow.AddDays(1)
                });
                continue;
            }

            if (workAuthors.EnumerateArray().Any(item =>
                item.ValueKind == JsonValueKind.Object && item.TryGetProperty("author", out var reference) &&
                reference.ValueKind == JsonValueKind.Object && reference.TryGetProperty("key", out var key) &&
                key.ValueKind == JsonValueKind.String && !authors.ContainsKey(key.GetString()!)))
            {
                db.OpenLibrarySkippedWorks.Add(new()
                {
                    WorkKey = edition.WorkKey,
                    RetryAfter = DateTime.UtcNow.AddDays(1)
                });
                continue;
            }

            var bookAuthors = FindAuthors(workAuthors, authors, existingAuthors);
            if (bookAuthors.Count == 0)
            {
                db.OpenLibrarySkippedWorks.Add(new()
                {
                    WorkKey = edition.WorkKey,
                    RetryAfter = DateTime.UtcNow.AddDays(1)
                });
                continue;
            }

            foreach (var author in bookAuthors.Where(a => db.Entry(a).State == EntityState.Detached))
            {
                db.Authors.Add(author);
                existingAuthors.Add(author);
            }

            if (category == null)
            {
                category = new Category("Книги");
                db.Categories.Add(category);
            }

            var text = description ?? "Описание отсутствует.";
            var book = new Book(edition.Title, text, placeholder, bookAuthors.Select(a => new BookAuthor(a)), new BookCategory(category));
            book.OpenLibraryCoverId = edition.CoverId;
            db.Books.Add(book);
            db.OpenLibraryRecords.Add(new OpenLibraryRecord
            {
                WorkKey = edition.WorkKey,
                EditionKey = edition.EditionKey,
                BookId = book.Id,
                SourceTitle = edition.Title,
                SourceDescription = text,
                CoverId = edition.CoverId
            });
            titles.Add(book.Title);
            count++;
        }

        await db.SaveChangesAsync(ct);
        return count;
    }

    private static string? Description(JsonElement work)
    {
        if (!work.TryGetProperty("description", out var element))
            return null;
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty("value", out var value))
            element = value;
        var text = element.ValueKind == JsonValueKind.String ? element.GetString()?.Trim() : null;
        return text is { Length: > 0 and <= 5000 } ? text : null;
    }

    private static List<Author> FindAuthors(JsonElement workAuthors, IReadOnlyDictionary<string, JsonElement> authors,
        List<Author> existing)
    {
        var result = new List<Author>();
        foreach (var item in workAuthors.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("author", out var reference) ||
                reference.ValueKind != JsonValueKind.Object || !reference.TryGetProperty("key", out var key) ||
                key.ValueKind != JsonValueKind.String || !authors.TryGetValue(key.GetString()!, out var data) ||
                data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("name", out var name) ||
                name.ValueKind != JsonValueKind.String)
                return new List<Author>();
            var parts = name.GetString()?.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts == null || parts.Length < 2)
                return new List<Author>();
            var firstName = string.Join(' ', parts[..^1]);
            var surname = parts[^1];
            if (firstName.Length > 50 || surname.Length > 50)
                return new List<Author>();
            var authorKey = key.GetString()!;
            if (authorKey.Length > 64 || !authorKey.StartsWith("/authors/OL", StringComparison.Ordinal))
                return new List<Author>();
            var identified = existing.Concat(result).FirstOrDefault(a => a.OpenLibraryAuthorKey == authorKey);
            if (identified != null)
            {
                if (!result.Contains(identified))
                    result.Add(identified);
                continue;
            }

            if (existing.Concat(result).Any(a => string.Equals(a.FirstName, firstName, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(a.Surname, surname, StringComparison.OrdinalIgnoreCase)))
                return new List<Author>();
            result.Add(new Author(firstName, surname) { OpenLibraryAuthorKey = authorKey });
        }

        return result;
    }
}
