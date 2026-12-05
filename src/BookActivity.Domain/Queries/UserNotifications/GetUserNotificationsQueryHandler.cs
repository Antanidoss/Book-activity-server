using System.Collections.Generic;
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
    : IRequestHandler<GetUserNotificationsQuery, IEnumerable<Notification>>
{
    public async Task<IEnumerable<Notification>> Handle(GetUserNotificationsQuery request,
        CancellationToken cancellationToken)
    {
        var specification = new NotificationByUserIdSpec(request.UserId);
        return await db.Notifications.Where(specification).ToListAsync(cancellationToken);
    }
}
