using BookActivity.Domain.Models;
using BookActivity.Domain.Specifications.BookSpecs;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Shared.Models;
using HotChocolate.Data;
using HotChocolate.Types;
using HotChocolate;
using System.Linq;
using System;
using System.Threading.Tasks;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Infrastructure.Data.Graphql.Queries
{
    [ExtendObjectType("Query")]
    public class BookQuery
    {
        private static readonly CatalogRatingRangeValidation RatingValidation = new();

        [UseOffsetPaging(IncludeTotalCount = true)]
        [UseProjection]
        [UseFiltering]
        [UseSorting]
        public Task<IQueryable<Book>> GetBooks(
            [Service] ISender mediator, int averageRatingFrom = BookOpinion.GradeMin,
            int averageRatingTo = BookOpinion.GradeMax, CatalogBookSort? sort = null, string search = null,
            CatalogRatingRangeInput ratingRange = null)
        {
            var range = ratingRange ?? new CatalogRatingRangeInput(averageRatingFrom, averageRatingTo);
            if (!RatingValidation.Validate(range).IsValid)
            {
                throw new GraphQLException(ErrorBuilder.New()
                    .SetMessage("Invalid rating range.")
                    .SetExtension("errorCode", (int)ApiErrorCode.InvalidCatalogRatingRange)
                    .Build());
            }

            return mediator.Send(new SearchBooks(range.From, range.To, sort, search));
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
