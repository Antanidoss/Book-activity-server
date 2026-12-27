using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using HotChocolate.Data;
using HotChocolate.Types;
using HotChocolate;
using System;
using System.Linq;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Infrastructure.Data.Graphql.Queries
{
    [ExtendObjectType("Query")]
    public class BookOpinionQuery
    {
        [UseOffsetPaging(IncludeTotalCount = true)]
        public IQueryable<ProfileReview> GetProfileReviews([Service] BookActivityContext context, Guid userId)
        {
            return context.BookOpinions
                .Where(o => o.UserId == userId)
                .OrderByDescending(o => o.TimeOfCreation)
                .ThenBy(o => o.Id)
                .Select(o => new ProfileReview
                {
                    Id = o.Id,
                    Grade = o.Grade,
                    Description = o.Description,
                    BookId = o.BookId,
                    BookTitle = o.Book.Title,
                    BookCoverUrl = BookCover.Url(o.BookId, o.Book.TimeOfCreation, o.Book.TimeOfUpdate,
                        o.Book.GoogleCoverIsbn),
                    BookOpenLibraryCoverId = o.Book.OpenLibraryCoverId
                });
        }

        [UseOffsetPaging(IncludeTotalCount = true)]
        [UseFiltering]
        [UseSorting]
        public IQueryable<BookOpinion> GetBookOpinions([Service] BookActivityContext context)
        {
            return context.BookOpinions.Include(o => o.User);
        }
    }
}
