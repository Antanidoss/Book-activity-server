using BookActivity.Domain.Models;
using BookActivity.Domain.Specifications.BookSpecs;
using BookActivity.Infrastructure.Data.EF;
using HotChocolate.Data;
using HotChocolate.Types;
using HotChocolate;
using System.Linq;
using System;
using System.Threading.Tasks;
using MediatR;

namespace BookActivity.Infrastructure.Data.Graphql.Queries
{
    [ExtendObjectType("Query")]
    public class BookQuery
    {
        [UseOffsetPaging(IncludeTotalCount = true)]
        [UseProjection]
        [UseFiltering]
        [UseSorting]
        public Task<IQueryable<Book>> GetBooks(
            [Service] ISender mediator, int averageRatingFrom = BookOpinion.GradeMin,
            int averageRatingTo = BookOpinion.GradeMax, CatalogBookSort? sort = null, string search = null)
        {
            return mediator.Send(new SearchBooks(averageRatingFrom, averageRatingTo, sort, search));
        }

        [UseOffsetPaging(IncludeTotalCount = true)]
        [UseProjection]
        public Task<IQueryable<Book>> GetWantedBooks([Service] ISender mediator, Guid userId) =>
            mediator.Send(new SearchWantedBooks(userId));

        [UseProjection]
        public IQueryable<Book> GetBookById([Service] BookActivityContext context, Guid bookId)
        {
            BookByIdSpec specification = new(bookId);

            return context.Books.Where(specification);
        }
    }
}
