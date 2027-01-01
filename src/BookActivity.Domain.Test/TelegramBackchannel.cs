using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookActivity.Api.Telegram;
using Hangfire;
using Hangfire.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace BookActivity.Domain.Test;

internal sealed class TelegramBackchannel : HttpMessageHandler
{
    public IConfiguration Config
    {
        get;
    } = new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string>
        {
            ["Telegram:BotToken"] = "123:test",
            ["Telegram:BotUsername"] = "@BookActivityBot",
            ["Telegram:ChannelUsername"] = "@book_activity"
        }).Build();

    public JobStorage Storage
    {
        get;
    }

    public List<JsonElement> Messages { get; } = [];

    public ConcurrentQueue<long> Offsets { get; } = new();

    public string Updates { get; set; } = "[]";

    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

    public TelegramBackchannel()
    {
        var state = new Dictionary<string, string>();
        var connection = new Mock<IStorageConnection>();
        connection.Setup(c => c.GetAllEntriesFromHash(It.IsAny<string>())).Returns(state);
        connection.Setup(c => c.SetRangeInHash(It.IsAny<string>(),
                It.IsAny<IEnumerable<KeyValuePair<string, string>>>()))
            .Callback<string, IEnumerable<KeyValuePair<string, string>>>((_, entries) =>
            {
                foreach (var entry in entries)
                {
                    state[entry.Key] = entry.Value;
                }
            });
        Storage = Mock.Of<JobStorage>(s => s.GetConnection() == connection.Object);
    }

    public TelegramBot CreateBot()
    {
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(nameof(TelegramBot))).Returns(() => new HttpClient(this, false));
        return new TelegramBot(factory.Object, Config, Storage, NullLogger<TelegramBot>.Instance);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = await request.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
        var url = request.RequestUri.AbsoluteUri;
        const string endpoint = "https://api.telegram.org/bot123:test/";
        if (url == endpoint + "getUpdates")
        {
            Offsets.Enqueue(body.GetProperty("offset").GetInt64());
            if (Updates == null)
            {
                await Task.Delay(Timeout.Infinite, ct);
            }

            return new HttpResponseMessage { Content = new StringContent($$"""{"ok":true,"result":{{Updates}}}""") };
        }

        Assert.That(url, Is.EqualTo(endpoint + "sendMessage"));
        Messages.Add(body);
        return new HttpResponseMessage(Status)
        {
            Content = JsonContent.Create(new { ok = Status == HttpStatusCode.OK })
        };
    }

    public string Link(int index, int row = 0) =>
        Messages[index].GetProperty("reply_markup").GetProperty("inline_keyboard")[row][0]
            .GetProperty("url").GetString();
}
