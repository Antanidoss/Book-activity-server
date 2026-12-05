using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Shared.Models;
using HotChocolate.Data;
using HotChocolate.Types;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using HotChocolate;

namespace BookActivity.Infrastructure.Data.Graphql.Queries
{
    [ExtendObjectType("Query")]
    public class NotificationQuery
    {
        [UseOffsetPaging(IncludeTotalCount = true)]
        [UseFiltering]
        [UseSorting]
        public IQueryable<Notification> GetNotifications(
            [FromServices] BookActivityContext context, [FromServices] IServiceProvider serviceProvider)
        {
            var curUser = serviceProvider.GetService<CurrentUser>();

            if (curUser == null)
                throw new GraphQLException(ErrorBuilder.New()
                    .SetMessage("Sign in to continue.").SetCode("UNAUTHENTICATED").Build());

            return context.Notifications.Include(n => n.FromUser).Where(n => n.ToUserId == curUser.Id);
        }
    }
}
