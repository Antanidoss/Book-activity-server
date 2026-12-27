using BookActivity.Domain.Models;
using BookActivity.Domain.Queries.UserNotifications;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Shared.Models;
using HotChocolate.Data;
using HotChocolate.Types;
using HotChocolate;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System;

namespace BookActivity.Infrastructure.Data.Graphql.Queries
{
    [ExtendObjectType("Query")]
    public class NotificationQuery
    {
        public Task<NotificationInbox> GetNotificationInbox(
            [Service] ISender sender, [Service] CurrentUser currentUser, [IsSelected("items")] bool withItems,
            CancellationToken ct, int skip = 0, int take = 20)
        {
            if (currentUser == null)
            {
                throw new GraphQLException(ErrorBuilder.New()
                    .SetMessage("Sign in to continue.").SetCode("UNAUTHENTICATED").Build());
            }

            return sender.Send(new GetNotificationInbox(currentUser.Id, skip, withItems ? take : 0), ct);
        }

        [UseOffsetPaging(IncludeTotalCount = true)]
        [UseFiltering]
        [UseSorting]
        public IQueryable<Notification> GetNotifications(
            [FromServices] BookActivityContext context, [FromServices] IServiceProvider serviceProvider)
        {
            var curUser = serviceProvider.GetService<CurrentUser>();

            if (curUser == null)
            {
                throw new GraphQLException(ErrorBuilder.New()
                    .SetMessage("Sign in to continue.").SetCode("UNAUTHENTICATED").Build());
            }

            return context.Notifications.Include(n => n.FromUser).Where(n => n.ToUserId == curUser.Id);
        }
    }
}
