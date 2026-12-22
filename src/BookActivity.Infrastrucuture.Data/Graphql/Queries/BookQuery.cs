using BookActivity.Domain.Commands.Feed;
using BookActivity.Domain.Commands.Shelves;
using BookActivity.Domain.Dna;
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
                            b.ImageData == null ? null : Convert.ToBase64String(b.ImageData), b.OpenLibraryCoverId))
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

        [UseOffsetPaging(IncludeTotalCount = true)]
        [UseProjection]
        [UseFiltering]
        [UseSorting]
        public Task<IQueryable<Book>> GetBooks(
            [Service] ISender mediator, int averageRatingFrom = BookOpinion.GradeMin,
            int averageRatingTo = BookOpinion.GradeMax, CatalogBookSort? sort = null, string search = null,
            CatalogRatingRangeInput ratingRange = null, string tag = null)
        {
            var range = ratingRange ?? new CatalogRatingRangeInput(averageRatingFrom, averageRatingTo);
            if (!RatingValidation.Validate(range).IsValid)
            {
                throw new GraphQLException(ErrorBuilder.New()
                    .SetMessage("Invalid rating range.")
                    .SetExtension("errorCode", (int)ApiErrorCode.InvalidCatalogRatingRange)
                    .Build());
            }

            return mediator.Send(new SearchBooks(range.From, range.To, sort, search, tag));
        }

        public Task<LibrarySection[]> GetLibraryPicks([Service] ISender mediator, [Service] IServiceProvider services,
            CancellationToken ct) =>
            mediator.Send(new GetLibraryPicks(services.GetService<CurrentUser>()?.Id), ct);

        public async Task<string[]> GetBookTags([Service] BookActivityContext context, Guid bookId, CancellationToken ct)
        {
            var analysis = await context.CurrentAnalyses().Where(a => a.BookId == bookId)
                .Select(a => new { a.TagKeys, a.Formats }).SingleOrDefaultAsync(ct);
            var keys = (analysis?.TagKeys ?? []).Where(BookTag.IsVisible).ToArray();
            var names = await context.TagNamesAsync(keys, ct);
            var formats = (analysis?.Formats ?? []).Where(BookTag.Formats.ContainsKey)
                .Select(key => BookTag.Formats[key]).Where(tag => !keys.Contains(tag.Key));
            return names.Concat(formats.Select(tag => tag.Name)).Distinct().ToArray();
        }

        [UseOffsetPaging(IncludeTotalCount = true)]
        [UseProjection]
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
