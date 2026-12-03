using System;
using Newtonsoft.Json;
using BookActivity.Domain.Core;
using BookActivity.Domain.Models.SendNotificationModels;
using MongoDB.Bson;

namespace BookActivity.Domain.Models;

public sealed class OutboxMessage
{
    public long Id
    {
        get; set;
    }
    public string MessageType
    {
        get; set;
    }
    public string Payload
    {
        get; set;
    }
    public string StreamKey
    {
        get; set;
    }
    public int Attempts
    {
        get; set;
    }
    public DateTime? NextAttemptAt
    {
        get; set;
    }
    public string LastError
    {
        get; set;
    }

    public static OutboxMessage Create<T>(T message) => new()
    {
        MessageType = typeof(T).Name,
        Payload = message is Event ? message.ToJson() : JsonConvert.SerializeObject(message),
        StreamKey = message switch
        {
            Event e => $"active-book:{e.AggregateId}",
            NotificationModel n => $"notification:{n.NotificationId}",
            _ => throw new ArgumentException("Unsupported outbox message.", nameof(message))
        }
    };
}
