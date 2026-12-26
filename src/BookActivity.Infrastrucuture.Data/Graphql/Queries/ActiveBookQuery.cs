using BookActivity.Domain.Models;
using HotChocolate.Data;
using HotChocolate.Types;
using HotChocolate;
using System.Linq;
using BookActivity.Shared.Models;
using System;
using System.Threading;
using System.Threading.Tasks;
using MediatR;

namespace BookActivity.Infrastructure.Data.Graphql.Queries
{
    [ExtendObjectType("Query")]
    public class ActiveBookQuery
    {
        public Task<LibraryPage> GetLibraryPage([Service] ISender mediator, [Service] CurrentUser curUser,
            int skip, int take, LibraryPageSort sort, CancellationToken ct, Guid? shelfId = null,
            bool withFullRead = true, bool? completed = null, string title = null)
        {
            if (curUser == null)
            {
                throw new GraphQLException(ErrorBuilder.New()
                    .SetMessage("Sign in to continue.").SetCode("UNAUTHENTICATED").Build());
            }

            return mediator.Send(new GetLibraryPage(curUser.Id, shelfId, withFullRead, completed, title,
                sort, skip, take), ct);
        }

        [UseOffsetPaging(IncludeTotalCount = true)]
        [UseProjection]
        [UseFiltering]
        [UseSorting]
        public Task<IQueryable<LibraryBook>> GetLibraryBooks(
            [Service] ISender mediator, [Service] CurrentUser curUser, Guid? shelfId,
            bool withFullRead = true, bool? completed = null)
        {
            if (curUser == null)
                throw new GraphQLException(ErrorBuilder.New()
                    .SetMessage("Sign in to continue.").SetCode("UNAUTHENTICATED").Build());

            return mediator.Send(new SearchLibraryBooks(curUser.Id, shelfId, withFullRead, completed));
        }

        [UseOffsetPaging(IncludeTotalCount = true)]
        [UseProjection]
        [UseFiltering]
        [UseSorting]
        public Task<IQueryable<ActiveBook>> GetActiveBooks(
            [Service] ISender mediator, [Service] CurrentUser curUser, Guid? userId,
            bool withFullRead = true, bool? completed = null)
        {
            if (!userId.HasValue && curUser == null)
                throw new GraphQLException(ErrorBuilder.New()
                    .SetMessage("Sign in to continue.").SetCode("UNAUTHENTICATED").Build());
            return mediator.Send(new SearchActiveBooks(userId ?? curUser.Id, withFullRead, completed));
        }
    }
}
