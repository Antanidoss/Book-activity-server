using System.Text.Json;
using BookActivity.Domain.Models;
using BookActivity.Domain.Commands.BookCommands.Validations;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Initialization;

public sealed class CatalogImporter
{
    public async Task<int> ImportAsync(BookActivityContext context, string directory)
    {
        directory = Path.GetFullPath(directory);
        var authors = await ReadAsync<SeedAuthor>(directory, "authors.json", a => a.Id);
        var categories = await ReadAsync<SeedCategory>(directory, "categories.json", c => c.Id);
        var books = await ReadAsync<SeedBook>(directory, "books.json", b => b.Id);
        var authorIds = authors.Select(a => a.Id).ToHashSet();
        var categoryIds = categories.Select(c => c.Id).ToHashSet();

        foreach (var author in authors)
        {
            ValidateText(author.FirstName, 50, $"Author {author.Id}: firstName");
            ValidateText(author.Surname, 50, $"Author {author.Id}: surname");
        }

        for (var index = 0; index < categories.Length; index++)
        {
            var category = categories[index];
            var title = category.Title?.Trim();
            ValidateText(title, 100, $"Category {category.Id}: title");
            categories[index] = category with
            {
                Title = title!
            };
        }

        ValidateUnique(categories.Select(c => c.Title), "category title", StringComparer.OrdinalIgnoreCase);

        var coverPaths = new Dictionary<Guid, string>();
        foreach (var book in books)
        {
            ValidateText(book.Title, 100, $"Book {book.Id}: title");
            ValidateText(book.Description, 5000, $"Book {book.Id}: description");
            if (!IsbnValidation.IsValid(book.Isbn))
                throw new InvalidDataException($"Book {book.Id}: invalid ISBN.");
            ValidateReferences(book.AuthorIds, authorIds, book.Id, "authorIds");
            ValidateReferences(book.CategoryIds, categoryIds, book.Id, "categoryIds");
            if (string.IsNullOrWhiteSpace(book.Cover) || book.Cover.IndexOfAny(['/', '\\', ':']) >= 0
                || book.Cover is "." or ".." || Path.IsPathRooted(book.Cover))
                throw new InvalidDataException($"Book {book.Id}: cover must be a filename inside covers/.");
            var path = Path.Combine(directory, "covers", book.Cover);
            if (!File.Exists(path) || new FileInfo(path).Length == 0)
                throw new InvalidDataException($"Book {book.Id}: missing or empty cover: {path}");
            coverPaths.Add(book.Id, path);
        }

        ValidateUnique(books.Select(b => b.Title), "book title");

        await using var transaction = await context.Database.BeginTransactionAsync();
        await context.AcquireLockAsync(Category.CreationLock);

        // Read metadata only: existing cover bytes can be much larger than the catalog itself.
        var existingAuthors = await context.Authors.AsNoTracking()
            .Select(a => new { a.Id, a.FirstName, a.Surname, a.OriginalName })
            .ToListAsync();
        var existingCategories = await context.Categories.AsNoTracking().Select(c => new { c.Id, c.Title })
            .ToListAsync();
        var existingBooks = await context.Books.AsNoTracking().Select(b => new { b.Id, b.Title }).ToListAsync();
        var knownAuthors = existingAuthors.Select(a => a.Id).ToHashSet();
        var knownCategories = existingCategories.Select(c => c.Id).ToHashSet();
        var knownBooks = existingBooks.Select(b => b.Id).ToHashSet();
        var authorNames = existingAuthors.ToLookup(a => (a.FirstName, a.Surname));
        var originalNames = existingAuthors.Where(a => a.OriginalName != null).ToLookup(a => a.OriginalName);
        var categoryNames = existingCategories.ToLookup(c => c.Title.Trim(), StringComparer.OrdinalIgnoreCase);
        var bookNames = existingBooks.ToLookup(b => b.Title);

        foreach (var author in authors.Where(a => !knownAuthors.Contains(a.Id)))
        {
            var name = author.FirstName + " " + author.Surname;
            var matches = authorNames[(author.FirstName, author.Surname)].Concat(originalNames[name]);
            RejectCollision($"Author '{name}'", author.Id, matches.Select(a => a.Id));
        }

        foreach (var category in categories.Where(c => !knownCategories.Contains(c.Id)))
            RejectCollision(
                $"Category '{category.Title}'", category.Id, categoryNames[category.Title].Select(c => c.Id));
        foreach (var book in books.Where(b => !knownBooks.Contains(b.Id)))
            RejectCollision($"Book '{book.Title}'", book.Id, bookNames[book.Title].Select(b => b.Id));

        context.Authors.AddRange(authors.Where(a => !knownAuthors.Contains(a.Id))
            .Select(a => new Author(a.FirstName, a.Surname) { Id = a.Id }));
        context.Categories.AddRange(categories.Where(c => !knownCategories.Contains(c.Id))
            .Select(c => new Category(c.Title) { Id = c.Id }));
        await context.SaveChangesAsync();

        var count = 0;
        foreach (var batch in books.Where(b => !knownBooks.Contains(b.Id)).Chunk(100))
        {
            foreach (var book in batch)
            {
                var image = await File.ReadAllBytesAsync(coverPaths[book.Id]);
                if (image.Length == 0)
                    throw new InvalidDataException($"Book {book.Id}: cover became empty during import.");
                context.Books.Add(new Book(book.Title, book.Description, image,
                    book.AuthorIds.Select(id => new BookAuthor(id)),
                    book.CategoryIds.Select(id => new BookCategory(id)).ToArray())
                {
                    Isbn = string.IsNullOrWhiteSpace(book.Isbn) ? null : book.Isbn.Trim(),
                    Id = book.Id
                });
            }

            await context.SaveChangesAsync();
            // Release each batch's image bytes while retaining the transaction for the whole import.
            context.ChangeTracker.Clear();
            count += batch.Length;
        }

        await transaction.CommitAsync();
        return count;
    }

    private static async Task<T[]> ReadAsync<T>(string directory, string file, Func<T, Guid> getId) where T : class
    {
        try
        {
            using var stream = File.OpenRead(Path.Combine(directory, file));
            var items = await JsonSerializer.DeserializeAsync<T[]>(stream,
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (items == null || items.Any(item => item == null || getId(item) == Guid.Empty))
                throw new InvalidDataException($"{file}: expected an array of records with non-empty UUID ids.");
            ValidateUnique(items.Select(getId), $"id in {file}");
            return items;
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{file}: invalid JSON: {exception.Message}", exception);
        }
    }

    private static void ValidateText(string? value, int maxLength, string field)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength)
            throw new InvalidDataException($"{field} must contain 1–{maxLength} characters.");
    }

    private static void ValidateReferences(Guid[]? ids, HashSet<Guid> knownIds, Guid bookId, string field)
    {
        if (ids == null || ids.Length == 0
            || ids.Distinct().Count() != ids.Length
            || ids.Any(id => !knownIds.Contains(id)))
            throw new InvalidDataException($"Book {bookId}: {field} must contain unique IDs defined in the catalog.");
    }

    private static void ValidateUnique<T>(IEnumerable<T> values, string field, IEqualityComparer<T>? comparer = null)
    {
        var seen = new HashSet<T>(comparer);
        foreach (var value in values)
            if (!seen.Add(value))
                throw new InvalidDataException($"Duplicate {field}: {value}");
    }

    private static void RejectCollision(string entity, Guid requestedId, IEnumerable<Guid> existingIds)
    {
        var ids = existingIds.ToArray();
        if (ids.Length > 0)
            throw new InvalidDataException(
                $"{entity} has catalog ID {requestedId}, but already exists with ID(s): {string.Join(", ", ids)}. " +
                "Confirm the matching record and use its existing ID in the JSON and all references. No records have been imported.");
    }
}
