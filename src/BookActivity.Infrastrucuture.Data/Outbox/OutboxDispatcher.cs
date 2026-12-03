using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Constants;
using BookActivity.Domain.Events.ActiveBookEvent;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Interfaces.Hubs;
using BookActivity.Domain.Models;
using BookActivity.Domain.Models.SendNotificationModels;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Newtonsoft.Json;

namespace BookActivity.Infrastructure.Data.Outbox;

public sealed class OutboxDispatcher(BookActivityContext db, IMongoDatabase mongo,
    IMediatorHandler mediator, INotificationsHub hub, ILogger<OutboxDispatcher> logger)
{
    public async Task<int> DispatchAsync(CancellationToken cancellationToken = default)
    {
        var attempted = 0;
        while (attempted < 100)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await DatabaseLock.AcquireAsync(db, 72431001, cancellationToken);
            var now = DateTime.UtcNow;
            var message = await db.OutboxMessages
                .Where(m => (m.NextAttemptAt == null || m.NextAttemptAt <= now) &&
                    !db.OutboxMessages.Any(earlier => earlier.StreamKey == m.StreamKey && earlier.Id < m.Id))
                .OrderBy(m => m.Id).FirstOrDefaultAsync(cancellationToken);
            if (message == null)
                break;
            attempted++;
            try
            {
                await DeliverAsync(message, cancellationToken);
                db.OutboxMessages.Remove(message);
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested)
            {
                await transaction.RollbackAsync(cancellationToken);
                await transaction.DisposeAsync();
                db.ClearChangeTracker();
                await using var retryTransaction = await db.Database.BeginTransactionAsync(cancellationToken);
                await DatabaseLock.AcquireAsync(db, 72431001, cancellationToken);
                var pending = await db.OutboxMessages.FindAsync(new object[] { message.Id }, cancellationToken);
                if (pending != null)
                {
                    pending.Attempts++;
                    pending.LastError = error.GetType().Name;
                    pending.NextAttemptAt = DateTime.UtcNow.AddSeconds(Math.Min(300, Math.Pow(2, Math.Min(pending.Attempts, 9))));
                    await db.SaveChangesAsync(cancellationToken);
                }

                await retryTransaction.CommitAsync(cancellationToken);
                logger.LogError(error, "Outbox message {MessageId} failed; its stream waits for retry", message.Id);
            }

            db.ClearChangeTracker();
        }

        return attempted;
    }

    private async Task DeliverAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        switch (message.MessageType)
        {
            case nameof(AddActiveBookEvent):
                await StoreAsync(message, EventMessageTypeConstants.AddActiveBook, cancellationToken);
                break;
            case nameof(UpdateActiveBookEvent):
                await StoreAsync(message, EventMessageTypeConstants.UpdateActiveBook, cancellationToken);
                await mediator.PublishEventsAsync(new[] { BsonSerializer.Deserialize<UpdateActiveBookEvent>(message.Payload) }, cancellationToken);
                break;
            case nameof(RemoveActiveBookEvent):
                await mediator.PublishEventsAsync(new[] { BsonSerializer.Deserialize<RemoveActiveBookEvent>(message.Payload) }, cancellationToken);
                break;
            case nameof(NotificationModel):
                var notification = JsonConvert.DeserializeObject<NotificationModel>(message.Payload);
                if (await db.Notifications.AnyAsync(n => n.Id == notification.NotificationId, cancellationToken))
                    await hub.SendAsync(notification).WaitAsync(cancellationToken);
                break;
            default:
                throw new InvalidOperationException($"Unknown outbox message: {message.MessageType}");
        }
    }

    private Task StoreAsync(OutboxMessage message, string collection, CancellationToken cancellationToken)
    {
        var document = BsonDocument.Parse(message.Payload);
        // The SQL identity is stable across retries and cannot collide with legacy ObjectId keys.
        document["_id"] = message.Id;
        return mongo.GetCollection<BsonDocument>(collection).ReplaceOneAsync(
            new BsonDocument("_id", message.Id), document, new ReplaceOptions { IsUpsert = true }, cancellationToken);
    }
}
