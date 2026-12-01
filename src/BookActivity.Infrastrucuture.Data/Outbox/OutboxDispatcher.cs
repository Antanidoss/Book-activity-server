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
    IMediatorHandler mediator, INotificationsHub hub)
{
    public async Task<int> DispatchAsync(CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // Serialize consumers across API instances so a delayed update cannot follow a deletion.
        await DatabaseLock.AcquireAsync(db, 72431001, cancellationToken);
        var messages = await db.OutboxMessages.OrderBy(m => m.Id).Take(100).ToListAsync(cancellationToken);
        foreach (var message in messages)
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
                        await hub.SendAsync(notification);
                    break;
                default:
                    throw new InvalidOperationException($"Unknown outbox message: {message.MessageType}");
            }
            db.OutboxMessages.Remove(message);
        }
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return messages.Count;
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
