using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using HotChocolate.Data;
using HotChocolate.Types;
using HotChocolate;
using System;
using System.Linq;
using BookActivity.Domain.Specifications.AppUserSpecs;
using System.Threading.Tasks;
using MediatR;
using Microsoft.EntityFrameworkCore;
using BookActivity.Shared.Models;
using Microsoft.Extensions.DependencyInjection;
using System.Threading;

namespace BookActivity.Infrastructure.Data.Graphql.Queries
{
    [ExtendObjectType("Query")]
    public class UserQuery
    {
        [UseOffsetPaging(IncludeTotalCount = true)]
        [UseFiltering]
        [UseSorting]
        public Task<IQueryable<AppUser>> GetUsers([Service] ISender mediator, [Service] IServiceProvider services,
            string name = null, string completedBook = null, string search = null, ReaderSort? sort = null,
            bool onlyUnfollowed = false)
        {
            var viewer = onlyUnfollowed ? services.GetService<CurrentUser>()?.Id : null;
            return mediator.Send(new SearchUsers(name, completedBook, search, sort, viewer));
        }

        public Task<ReaderSection[]> GetReaderPicks([Service] ISender mediator, [Service] IServiceProvider services,
            CancellationToken ct) =>
            services.GetService<CurrentUser>() is { } user
                ? mediator.Send(new GetReaderPicks(user.Id), ct)
                : Task.FromResult(Array.Empty<ReaderSection>());

        [UseOffsetPaging(IncludeTotalCount = true)]
        public Task<IQueryable<AppUser>> GetFollowUsers([Service] ISender mediator, Guid userId, bool followers)
        {
            return mediator.Send(new SearchFollowUsers(userId, followers));
        }

        public AppUser GetUserById([Service] BookActivityContext context, Guid userId)
        {
            return context.Users.Include(u => u.FavoriteCategories).FirstOrDefault(new AppUserByIdSpec(userId));
        }
    }
}
