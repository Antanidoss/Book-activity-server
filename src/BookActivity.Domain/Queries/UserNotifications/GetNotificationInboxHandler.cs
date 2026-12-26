using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Queries.UserNotifications;

internal sealed class GetNotificationInboxHandler(IDbContext db)
    : IRequestHandler<GetNotificationInbox, NotificationInbox>
{
    public async Task<NotificationInbox> Handle(GetNotificationInbox request, CancellationToken ct)
    {
        var notices = db.Notifications.Where(n => n.ToUserId == request.UserId);
        var count = await notices.CountAsync(ct);
        if (request.Take is <= 0 or > 20 || request.Skip < 0 || request.Skip >= count)
        {
            return new(count, []);
        }

        var items = await notices.OrderByDescending(n => n.TimeOfCreation).ThenBy(n => n.Id)
            .Skip(request.Skip).Take(request.Take)
            .Select(n => new NotificationInboxItem(n.Id, n.Description,
                n.FromUserId == null ? null : new NotificationSender(n.FromUserId.Value,
                    n.FromUser.AvatarImage == null ? null : $"/userNotification/{n.FromUserId}/avatar")))
            .ToArrayAsync(ct);

        return new(count, items);
    }
}
