using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;

namespace BookActivity.Initialization;

internal sealed class OpenLibraryCategories(BookActivityContext db, List<Category> categories)
{
    private const string LegacyCategory = "Книги";

    private Category Resolve(string title)
    {
        Category? Find(string? name) => categories.FirstOrDefault(c =>
            string.Equals(c.Title, name, StringComparison.OrdinalIgnoreCase));

        var category = Find(title) ?? Find(OpenLibraryGenres.SeedTitle(title));
        if (category != null)
            return category;

        category = new Category(title);
        categories.Add(category);
        db.Categories.Add(category);
        return category;
    }

    public BookCategory[] CreateLinks(IReadOnlyList<string> titles) => titles.Select(Resolve).DistinctBy(c => c.Id)
        .Select(c => new BookCategory(c) { CategoryId = c.Id }).ToArray();

    public void Refresh(Book book, OpenLibraryRecord record, IReadOnlyList<string> titles)
    {
        var current = book.BookCategories;
        // Old imports owned exactly one link to «Книги». Other legacy sets may be editorial.
        var owned = record.SourceCategoryIds == null
            ? current.Count == 1 && current.Single().Category.Title == LegacyCategory
            : current.Select(c => c.CategoryId).ToHashSet().SetEquals(record.SourceCategoryIds);
        if (!owned || (titles.Count == 0 && record.SourceCategoryIds is { Length: > 0 }))
            return;

        var desired = titles.Select(Resolve).DistinctBy(c => c.Id).ToArray();
        var ids = desired.Select(c => c.Id).Order().ToArray();
        foreach (var link in current.Where(c => !ids.Contains(c.CategoryId)).ToArray())
        {
            current.Remove(link);
            db.Remove(link);
        }

        foreach (var category in desired.Where(c => !current.Any(link => link.CategoryId == c.Id)))
        {
            var link = new BookCategory(category) { BookId = book.Id, CategoryId = category.Id };
            current.Add(link);
            db.Add(link);
        }

        record.SourceCategoryIds = ids;
    }
}
