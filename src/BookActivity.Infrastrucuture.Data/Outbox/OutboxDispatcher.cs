using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces.Hubs;
using BookActivity.Domain.Models;
using BookActivity.Domain.Models.SendNotificationModels;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;

namespace BookActivity.Infrastructure.Data.Outbox;

public sealed class OutboxDispatcher(BookActivityContext db,
    INotificationsHub hub, ILogger<OutboxDispatcher> logger)
{
    public async Task<int> DispatchAsync(CancellationToken cancellationToken = default)
    {
        var ready = db.OutboxMessages.AsNoTracking()
            .Where(m => (m.NextAttemptAt == null || m.NextAttemptAt <= DateTime.UtcNow) &&
                !db.OutboxMessages.Any(earlier => earlier.StreamKey == m.StreamKey && earlier.Id < m.Id));
        var attempted = 0;
        while (attempted < 100)
        {
            // PostgreSQL supplies both the clock and the exact timestamp precision for the lease.
            var candidate = await ready.OrderBy(m => m.Id)
                .Select(m => new { Message = m, LeaseUntil = DateTime.UtcNow.AddMinutes(1) })
                .FirstOrDefaultAsync(cancellationToken);
            if (candidate == null)
            {
                break;
            }

            var message = candidate.Message;
            var leaseUntil = candidate.LeaseUntil;
            var claimed = await ready
                .Where(m => m.Id == message.Id && m.NextAttemptAt == message.NextAttemptAt &&
                    leaseUntil > DateTime.UtcNow)
                .ExecuteUpdateAsync(setters => setters.SetProperty(m => m.NextAttemptAt, leaseUntil), cancellationToken);
            if (claimed == 0)
            {
                continue;
            }

            attempted++;
            var reserved = db.OutboxMessages.Where(m => m.Id == message.Id &&
                m.NextAttemptAt == leaseUntil && m.NextAttemptAt > DateTime.UtcNow);
            try
            {
                await DeliverAsync(message, cancellationToken);
                await reserved.ExecuteDeleteAsync(cancellationToken);
            }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested)
            {
                var attempts = message.Attempts + 1;
                logger.LogError(error, "Outbox message {MessageId} of type {MessageType} failed on attempt {Attempt}",
                    message.Id, message.MessageType, attempts);
                var delay = Math.Min(300, Math.Pow(2, Math.Min(attempts, 9)));
                await reserved.ExecuteUpdateAsync(setters => setters
                    .SetProperty(m => m.Attempts, attempts)
                    .SetProperty(m => m.LastError, error.GetType().Name)
                    .SetProperty(m => m.NextAttemptAt, m => DateTime.UtcNow.AddSeconds(delay)), cancellationToken);
            }

            db.ClearChangeTracker();
        }

        return attempted;
    }

    private async Task DeliverAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        switch (message.MessageType)
        {
            case nameof(NotificationModel):
                var notification = JsonConvert.DeserializeObject<NotificationModel>(message.Payload);
                if (await db.Notifications.AnyAsync(n => n.Id == notification.NotificationId, cancellationToken))
                {
                    await hub.SendAsync(notification).WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
                }

                break;
            default:
                throw new InvalidOperationException($"Unknown outbox message: {message.MessageType}");
        }
    }
}
