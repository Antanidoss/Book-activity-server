using BookActivity.Shared.Models;
using System;

namespace BookActivity.Domain.Queries.AppUserQueries.GetCurrentUser
{
    public sealed class GetCurrentUserQuery : Query<CurrentUser>
    {
        public readonly Guid UserId;
        public readonly string[] Roles;

        public GetCurrentUserQuery(Guid userId, string[] roles = null)
        {
            UserId = userId;
            Roles = roles;
        }
    }
}
