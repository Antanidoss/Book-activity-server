using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Domain.Specifications.NotificationSpecs;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Queries.UserNotifications;

internal sealed class GetUserNotificationsQueryHandler(IDbContext db)
    : IRequestHandler<GetUserNotificationsQuery, UserNotification[]>
{
    public Task<UserNotification[]> Handle(GetUserNotificationsQuery request, CancellationToken ct)
    {
        var specification = new NotificationByUserIdSpec(request.UserId);
        IQueryable<Notification> notices = db.Notifications.Where(specification)
            .OrderByDescending(n => n.TimeOfCreation).ThenBy(n => n.Id);
        if (request.Skip.HasValue || request.Take.HasValue)
        {
            notices = notices.Skip(request.Skip ?? 0).Take(request.Take ?? GetUserNotificationsQuery.PageSize);
        }

        return notices.Select(n => new UserNotification(n.Id, n.Description)).ToArrayAsync(ct);
    }
}
