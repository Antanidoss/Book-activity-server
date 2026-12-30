using BookActivity.Domain.Commands.Feed;
using BookActivity.Domain.Commands.Shelves;
using BookActivity.Domain.Models;
using BookActivity.Domain.Specifications.BookSpecs;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Shared.Models;
using HotChocolate.Data;
using HotChocolate.Types;
using HotChocolate;
using System.Linq;
using System;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Infrastructure.Data.Graphql.Queries
{
    [ExtendObjectType("Query")]
    public class BookQuery
    {
        private static readonly CatalogRatingRangeValidation RatingValidation = new();

        private static IQueryable<BookShelf> VisibleShelves(BookActivityContext context, IServiceProvider services,
            Guid userId)
        {
            var isOwner = services.GetService<CurrentUser>()?.Id == userId;
            return context.BookShelves.Where(s => s.UserId == userId && (isOwner || s.IsPublic));
        }

        public async Task<ProfileShelfLayout> GetProfileShelves([Service] BookActivityContext context,
            [Service] IServiceProvider services, Guid userId, CancellationToken ct)
        {
            var shelves = await VisibleShelves(context, services, userId)
                .OrderBy(s => s.CreatedAt).ThenBy(s => s.Id)
                .Select(s => new ProfileShelf(s.Id, s.Name, s.IsPublic, s.Items.Count,
                    s.Items.Select(i => i.Book).OrderBy(b => b.Title).ThenBy(b => b.Id).Take(3)
                        .Select(b => new FeedBook(b.Id, b.Title,
                            BookCover.Url(b.Id, b.TimeOfCreation, b.TimeOfUpdate, b.GoogleCoverIsbn),
                            b.OpenLibraryCoverId))
                        .ToArray()))
                .ToArrayAsync(ct);
            var saved = await context.Users.Where(u => u.Id == userId).Select(u => u.ShelfOrder).SingleOrDefaultAsync(ct);
            return new ProfileShelfLayout(shelves, ShelfLayout.ResolveOrder(saved, shelves.Select(s => s.Id)));
        }

        [UseOffsetPaging(IncludeTotalCount = true)]
        [UseProjection]
        public IQueryable<Book> GetProfileShelfBooks([Service] BookActivityContext context,
            [Service] IServiceProvider services, Guid userId, Guid shelfId) =>
            VisibleShelves(context, services, userId).Where(s => s.Id == shelfId)
                .SelectMany(s => s.Items).Select(i => i.Book).OrderBy(b => b.Title).ThenBy(b => b.Id);

        [UseOffsetPaging(IncludeTotalCount = true, ProviderName = nameof(CatalogPagingProvider))]
        [UseProjection]
        [UseFiltering]
        [UseSorting]
        public Task<IQueryable<Book>> GetBooks(
            [Service] ISender mediator, CancellationToken ct, int averageRatingFrom = BookOpinion.GradeMin,
            int averageRatingTo = BookOpinion.GradeMax, CatalogBookSort? sort = null, string search = null,
            CatalogRatingRangeInput ratingRange = null, string tag = null, string[] tags = null)
        {
            var range = ratingRange ?? new CatalogRatingRangeInput(averageRatingFrom, averageRatingTo);
            if (!RatingValidation.Validate(range).IsValid)
            {
                throw new GraphQLException(ErrorBuilder.New()
                    .SetMessage("Invalid rating range.")
                    .SetExtension("errorCode", (int)ApiErrorCode.InvalidCatalogRatingRange)
                    .Build());
            }

            if (!string.IsNullOrWhiteSpace(tag))
            {
                tags = [tag, .. tags ?? []];
            }

            return mediator.Send(new SearchBooks(range.From, range.To, sort, search, tags), ct);
        }

        public Task<LibrarySection[]> GetLibraryPicks([Service] ISender mediator, [Service] IServiceProvider services,
            CancellationToken ct) =>
            mediator.Send(new GetLibraryPicks(services.GetService<CurrentUser>()?.Id), ct);

        public Task<string[]> GetBookTags([Service] ISender mediator, Guid bookId, CancellationToken ct) =>
            mediator.Send(new GetCatalogTags(bookId), ct);

        public Task<Book[]> GetBookDetails([Service] ISender mediator, Guid bookId, CancellationToken ct) =>
            mediator.Send(new GetCatalogDetails(bookId), ct);

        public Task<AuthorSuggestions> GetAuthorSuggestions([Service] ISender mediator, string name, int take,
            CancellationToken ct) => mediator.Send(new FindCatalogAuthors(name, take), ct);

        public Task<string[]> GetTagSuggestions([Service] ISender mediator, string title, int take,
            CancellationToken ct) => mediator.Send(new FindCatalogTags(title, take), ct);

        public Task<CategorySuggestions> GetCategorySuggestions([Service] ISender mediator, string title, int take,
            CancellationToken ct) => mediator.Send(new FindCatalogCategories(title, take), ct);

        [UseOffsetPaging(IncludeTotalCount = true)]
        [UseProjection]
        [UseFiltering(typeof(WantedBookFilter))]
        public Task<IQueryable<Book>> GetWantedBooks([Service] ISender mediator, [Service] IServiceProvider services,
            Guid userId) =>
            mediator.Send(new SearchWantedBooks(userId, services.GetService<CurrentUser>()?.Id == userId));

        [UseProjection]
        public IQueryable<Book> GetBookById([Service] BookActivityContext context, Guid bookId)
        {
            BookByIdSpec specification = new(bookId);

            return context.Books.Where(specification);
        }
    }
}
