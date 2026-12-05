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

namespace BookActivity.Infrastructure.Data.Graphql.Queries
{
    [ExtendObjectType("Query")]
    public class UserQuery
    {
        [UseOffsetPaging(IncludeTotalCount = true)]
        [UseFiltering]
        [UseSorting]
        public Task<IQueryable<AppUser>> GetUsers([Service] ISender mediator, string name = null,
            string completedBook = null)
        {
            return mediator.Send(new SearchUsers(name, completedBook));
        }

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
