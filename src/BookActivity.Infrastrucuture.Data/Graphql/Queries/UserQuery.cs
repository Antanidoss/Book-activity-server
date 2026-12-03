using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using HotChocolate.Data;
using HotChocolate.Types;
using HotChocolate;
using System;
using System.Linq;
using BookActivity.Domain.Specifications.AppUserSpecs;

namespace BookActivity.Infrastructure.Data.Graphql.Queries
{
    [ExtendObjectType("Query")]
    public class UserQuery
    {
        [UseOffsetPaging(IncludeTotalCount = true)]
        [UseFiltering]
        [UseSorting]
        public IQueryable<AppUser> GetUsers([Service] BookActivityContext context, string name = null, string completedBook = null)
        {
            var users = context.Users.AsQueryable();
            if (!string.IsNullOrWhiteSpace(name))
            {
                var search = name.Trim().ToLower();
                users = users.Where(u => u.UserName.ToLower().Contains(search));
            }
            if (!string.IsNullOrWhiteSpace(completedBook))
            {
                var search = completedBook.Trim().ToLower();
                users = users.Where(u => u.ActiveBooks.Any(b => b.NumberPagesRead >= b.TotalNumberPages && b.Book.Title.ToLower().Contains(search)));
            }
            return users;
        }

        [UseOffsetPaging(IncludeTotalCount = true)]
        public IQueryable<AppUser> GetFollowUsers([Service] BookActivityContext context, Guid userId, bool followers)
        {
            return followers
                ? context.Subscriptions.Where(s => s.SubscribedUserId == userId).Select(s => s.UserWhoSubscribed).OrderBy(u => u.Id)
                : context.Subscriptions.Where(s => s.UserIdWhoSubscribed == userId).Select(s => s.SubscribedUser).OrderBy(u => u.Id);
        }

        public AppUser GetUserById([Service] BookActivityContext context, Guid userId)
        {
            return context.Users.FirstOrDefault(new AppUserByIdSpec(userId));
        }
    }
}
