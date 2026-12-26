namespace BookActivity.Domain.Queries.UserNotifications;

public sealed record NotificationInbox(int TotalCount, NotificationInboxItem[] Items);
