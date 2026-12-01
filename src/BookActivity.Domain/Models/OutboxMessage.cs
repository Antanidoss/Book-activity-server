using Newtonsoft.Json;
using BookActivity.Domain.Core;
using MongoDB.Bson;

namespace BookActivity.Domain.Models;

public sealed class OutboxMessage
{
    public long Id { get; set; }
    public string MessageType { get; set; }
    public string Payload { get; set; }

    public static OutboxMessage Create<T>(T message) => new()
    {
        MessageType = typeof(T).Name,
        Payload = message is Event ? message.ToJson() : JsonConvert.SerializeObject(message)
    };
}
