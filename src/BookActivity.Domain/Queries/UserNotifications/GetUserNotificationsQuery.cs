using System;
using System.Collections.Generic;
using BookActivity.Domain.Models;

namespace BookActivity.Domain.Queries.UserNotifications;

public sealed class GetUserNotificationsQuery(Guid userId) : Query<IEnumerable<Notification>>
{
    public Guid UserId { get; } = userId;
}
