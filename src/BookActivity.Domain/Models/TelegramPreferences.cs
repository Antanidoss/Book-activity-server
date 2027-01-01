using System;

namespace BookActivity.Domain.Models;

public sealed class TelegramPreferences
{
    public Guid UserId
    {
        get; set;
    }
    public bool Notifications
    {
        get; set;
    }
    public bool Reminders
    {
        get; set;
    }
    public bool Weekly
    {
        get; set;
    }
    public DateTime NotificationsSinceUtc
    {
        get; set;
    }
    public DateTime? LastNotificationUtc
    {
        get; set;
    }
    public DateTime? LastReminderUtc
    {
        get; set;
    }
    public DateTime? LastWeeklyUtc
    {
        get; set;
    }
}
