using BookActivity.Domain.Cache;
using BookActivity.Domain.Dna;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Infrastructure.Data.Graphql.Queries;

public sealed record AuthorSuggestion(Guid Id, string FirstName, string Surname);
public sealed record AuthorSuggestions(AuthorSuggestion[] Items);
public sealed record CategorySuggestion(Guid Id, string Title);
public sealed record CategorySuggestions(CategorySuggestion[] Items);

internal sealed record FindCatalogAuthors(string Name, int Take) : IRequest<AuthorSuggestions>;
internal sealed record FindCatalogCategories(string Title, int Take) : IRequest<CategorySuggestions>;
internal sealed record GetCatalogDetails(Guid BookId) : IRequest<Book[]>;
internal sealed record GetCatalogTags(Guid BookId) : IRequest<string[]>;

internal sealed class CatalogLookupHandler(BookActivityContext db, CatalogCache cache) :
    IRequestHandler<FindCatalogAuthors, AuthorSuggestions>,
    IRequestHandler<FindCatalogCategories, CategorySuggestions>,
    IRequestHandler<GetCatalogDetails, Book[]>,
    IRequestHandler<FindCatalogTags, string[]>,
    IRequestHandler<GetCatalogTags, string[]>
{
    private const int MaxSuggestions = 20;
    private static readonly TimeSpan BookLifetime = TimeSpan.FromHours(1);

    public Task<AuthorSuggestions> Handle(FindCatalogAuthors request, CancellationToken ct)
    {
        if (request.Name is null or { Length: > 256 } || request.Name.Contains('\0') || request.Take < 1)
        {
            return Task.FromResult(new AuthorSuggestions([]));
        }

        var term = request.Name.ToLower();
        var take = Math.Min(MaxSuggestions, request.Take);
        return cache.GetAsync(CatalogPart.Authors, (term, take), TimeSpan.FromMinutes(15), async () =>
            new AuthorSuggestions(await db.Authors
                .Where(a => a.FirstName.ToLower().Contains(term) || a.Surname.ToLower().Contains(term)
                    || a.OriginalName.ToLower().Contains(term))
                .OrderBy(a => a.Surname).ThenBy(a => a.FirstName).ThenBy(a => a.Id)
                .Take(take).Select(a => new AuthorSuggestion(a.Id, a.FirstName, a.Surname))
                .ToArrayAsync(ct)), ct);
    }

    public async Task<CategorySuggestions> Handle(FindCatalogCategories request, CancellationToken ct)
    {
        if (request.Title is null or { Length: > 100 } || request.Take < 1)
        {
            return new([]);
        }

        var categories = await cache.GetAsync(CatalogPart.Categories, Guid.Empty, TimeSpan.FromDays(1),
            () => db.Categories.OrderBy(c => c.Title).ThenBy(c => c.Id)
                .Select(c => new CategorySuggestion(c.Id, c.Title)).ToArrayAsync(ct), ct);
        return new(categories.Where(c => c.Title.Contains(request.Title, StringComparison.OrdinalIgnoreCase))
            .Take(Math.Min(request.Take, MaxSuggestions)).ToArray());
    }

    public async Task<string[]> Handle(FindCatalogTags request, CancellationToken ct)
    {
        if (request.Title is null or { Length: > BookTag.MaxLength } || request.Take < 1)
        {
            return [];
        }

        var names = await cache.GetAsync(CatalogPart.TagSuggestions, Guid.Empty, BookLifetime,
            () => LoadTagSuggestions(ct), ct);
        var term = request.Title.Trim();
        return names.Where(name => name.Contains(term, StringComparison.OrdinalIgnoreCase))
            .Take(Math.Min(request.Take, MaxSuggestions)).ToArray();
    }

    private async Task<string[]> LoadTagSuggestions(CancellationToken ct)
    {
        var analyses = db.CurrentAnalyses();
        var keys = await analyses.SelectMany(a => a.TagKeys).Distinct().ToArrayAsync(ct);
        var formats = await analyses.SelectMany(a => a.Formats).Distinct().ToArrayAsync(ct);
        var names = await TagNames(keys, formats, ct);
        return names.Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public Task<Book[]> Handle(GetCatalogDetails request, CancellationToken ct) =>
        cache.GetAsync(CatalogPart.Details, request.BookId, BookLifetime,
            () => db.Books.AsNoTracking().Where(b => b.Id == request.BookId)
                .Select(b => new Book(b.Id)
                {
                    Title = b.Title,
                    PublicEditionId = b.PublicEditionId,
                    Description = b.Description,
                    Isbn = b.Isbn,
                    IsDescriptionMachineTranslated = b.IsDescriptionMachineTranslated,
                    GoogleCoverIsbn = b.GoogleCoverIsbn,
                    OpenLibraryCoverId = b.OpenLibraryCoverId,
                    TimeOfCreation = b.TimeOfCreation,
                    TimeOfUpdate = b.TimeOfUpdate,
                    BookAuthors = b.BookAuthors.Select(a => new BookAuthor(a.Author)
                    {
                        Id = a.Id,
                        AuthorId = a.AuthorId,
                        BookId = a.BookId,
                        TimeOfCreation = a.TimeOfCreation,
                        TimeOfUpdate = a.TimeOfUpdate
                    }).ToArray(),
                    BookCategories = b.BookCategories.Select(c => new BookCategory(c.Category)
                    {
                        Id = c.Id,
                        CategoryId = c.CategoryId,
                        BookId = c.BookId,
                        TimeOfCreation = c.TimeOfCreation,
                        TimeOfUpdate = c.TimeOfUpdate
                    }).ToArray()
                }).ToArrayAsync(ct), ct);

    public Task<string[]> Handle(GetCatalogTags request, CancellationToken ct) =>
        cache.GetAsync(CatalogPart.Tags, request.BookId, BookLifetime, () => LoadTags(request.BookId, ct), ct);

    private async Task<string[]> LoadTags(Guid bookId, CancellationToken ct)
    {
        var analysis = await db.CurrentAnalyses().Where(a => a.BookId == bookId)
            .Select(a => new { a.TagKeys, a.Formats }).SingleOrDefaultAsync(ct);
        return await TagNames(analysis?.TagKeys ?? [], analysis?.Formats ?? [], ct);
    }

    private async Task<string[]> TagNames(string[] tagKeys, string[] formatKeys, CancellationToken ct)
    {
        var keys = tagKeys.Where(BookTag.IsVisible).ToArray();
        var names = await db.TagNamesAsync(keys, ct);
        var formats = formatKeys.Where(BookTag.Formats.ContainsKey)
            .Select(key => BookTag.Formats[key]).Where(tag => !keys.Contains(tag.Key));
        return names.Concat(formats.Select(tag => tag.Name)).Distinct().ToArray();
    }
}
