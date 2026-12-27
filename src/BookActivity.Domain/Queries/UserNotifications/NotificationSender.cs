using System;

namespace BookActivity.Domain.Queries.UserNotifications;

public sealed record NotificationSender(Guid Id, string AvatarUrl);
