using System;

namespace BookActivity.Domain.Queries.UserNotifications;

public sealed record NotificationInboxItem(Guid Id, string Description, NotificationSender FromUser);
