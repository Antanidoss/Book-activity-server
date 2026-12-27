using System;

namespace BookActivity.Domain.Queries.UserNotifications;

public sealed record UserNotification(Guid Id, string Description);

public sealed class GetUserNotificationsQuery(Guid userId, int? skip = null, int? take = null) : Query<UserNotification[]>
{
    public const int PageSize = 20;

    public Guid UserId { get; } = userId;

    public int? Skip { get; } = skip;

    public int? Take { get; } = take;
}
