using System.Globalization;
using System.Net;
using System.Text.Json;
using Hangfire;

namespace BookActivity.Api.Telegram;

public sealed class TelegramBot(IHttpClientFactory clients, IConfiguration configuration, JobStorage storage,
    ILogger<TelegramBot> logger) : BackgroundService
{
    private const string BotUsername = "Telegram:BotUsername";
    private const string BotToken = "Telegram:BotToken";
    private const string Offset = "offset";
    private const string Received = "received";
    private const string Start = "/start";
    internal const string Feed = "feed";
    private readonly string bot = Username(configuration[BotUsername]);
    private readonly string channel = Username(configuration["Telegram:ChannelUsername"]);
    private readonly string token = configuration[BotToken];

    private static string Username(string value)
    {
        var name = value?.Trim().TrimStart('@');
        return name is { Length: >= 5 and <= 32 } && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
            ? name : null;
    }

    internal static bool Enabled(IConfiguration config) =>
        !string.IsNullOrWhiteSpace(config[BotToken]) && Username(config[BotUsername]) != null;

    internal bool PublishToChannel => channel != null &&
        bool.TryParse(configuration["Telegram:PublishToChannel"], out var enabled) && enabled;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await PollAsync(stoppingToken))
                {
                    continue;
                }
            }
            catch (Exception ex)
            {
                stoppingToken.ThrowIfCancellationRequested();
                // The Bot API puts the token in the request URL. Never log the exception or payload.
                logger.LogWarning("Telegram polling failed ({ErrorType})", ex.GetType().Name);
            }

            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
    }

    public async Task<bool> PollAsync(CancellationToken ct)
    {
        using var connection = storage.GetConnection();
        var key = $"telegram-poll-{bot}";
        using var gate = connection.AcquireDistributedLock(key, TimeSpan.FromSeconds(1));
        var state = connection.GetAllEntriesFromHash(key);
        // Telegram can randomize the next update ID after a week of inactivity.
        long offset = 0;
        if (long.TryParse(state?.GetValueOrDefault(Received), out var received) &&
            received >= DateTimeOffset.UtcNow.AddDays(-6).ToUnixTimeSeconds())
        {
            long.TryParse(state.GetValueOrDefault(Offset), out offset);
        }

        var response = await PostAsync("getUpdates", new
        {
            offset,
            limit = 20,
            timeout = 20,
            allowed_updates = new[] { "message" }
        }, ct);
        foreach (var update in response.GetProperty("result").EnumerateArray())
        {
            var id = update.GetProperty("update_id").GetInt64();
            if (id < offset)
            {
                continue;
            }

            if (update.TryGetProperty("message", out var message) && IsPrivateStart(message, out var userId) &&
                !await SendAsync(userId, "Добро пожаловать в Book Activity! Выбирайте книги, отмечайте прогресс " +
                    "и делитесь впечатлениями. Уведомления можно включить в настройках.", Feed, true, ct))
            {
                return false;
            }

            offset = id + 1;
            connection.SetRangeInHash(key, new Dictionary<string, string>
            {
                [Offset] = offset.ToString(CultureInfo.InvariantCulture),
                [Received] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)
            });
        }

        return true;
    }

    private bool IsPrivateStart(JsonElement message, out long userId)
    {
        static JsonElement Field(JsonElement parent, string name) =>
            parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var field) ? field : default;

        userId = 0;
        var chat = Field(message, "chat");
        var sender = Field(message, "from");
        var chatId = Field(chat, "id");
        var senderId = Field(sender, "id");
        var text = Field(message, "text");
        if (Field(chat, "type").ToString() != "private" || Field(sender, "is_bot").ValueKind == JsonValueKind.True ||
            chatId.ValueKind != JsonValueKind.Number || !chatId.TryGetInt64(out userId) || userId <= 0 ||
            senderId.ValueKind != JsonValueKind.Number || !senderId.TryGetInt64(out var from) || from != userId ||
            text.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var command = text.GetString()?.Split(' ', 2)[0];
        return command == Start || string.Equals(command, $"{Start}@{bot}", StringComparison.OrdinalIgnoreCase);
    }

    internal Task<bool> NotifyAsync(long userId, string text, string target, CancellationToken ct) =>
        userId > 0 ? SendAsync(userId, text, target, false, ct) : Task.FromResult(false);

    internal Task<bool> PublishAsync(string text, Guid bookId, CancellationToken ct) =>
        PublishToChannel ? SendAsync($"@{channel}", text, $"book_{bookId}", false, ct) : Task.FromResult(false);

    private async Task<bool> SendAsync(object chat, string text, string target, bool welcome, CancellationToken ct)
    {
        var app = $"https://t.me/{bot}?startapp=";
        var label = chat is string ? "Открыть книгу" : "Открыть приложение";
        var buttons = new List<object[]>
        {
            new[] { new { text = label, url = app + target } }
        };
        if (welcome && channel != null)
        {
            buttons.Add([new { text = "Канал Book Activity", url = $"https://t.me/{channel}" }]);
        }

        if (chat is long)
        {
            buttons.Add([new { text = "Настройки уведомлений", url = app + "settings" }]);
        }

        try
        {
            await PostAsync("sendMessage", new
            {
                chat_id = chat,
                text,
                link_preview_options = new
                {
                    is_disabled = true
                },
                reply_markup = new
                {
                    inline_keyboard = buttons
                }
            }, ct);
            return true;
        }
        catch (HttpRequestException ex) when (chat is long &&
            ex.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.BadRequest)
        {
            // A blocked or unopened private chat must not block delivery to other readers.
            return true;
        }
        catch (Exception ex)
        {
            ct.ThrowIfCancellationRequested();
            logger.LogWarning("Telegram delivery failed ({ErrorType})", ex.GetType().Name);
            return false;
        }
    }

    private async Task<JsonElement> PostAsync(string method, object body, CancellationToken ct)
    {
        using var client = clients.CreateClient(nameof(TelegramBot));
        var url = $"https://api.telegram.org/bot{token}/{method}";
        using var response = await client.PostAsJsonAsync(url, body, ct);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var error = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            if (error.TryGetProperty("parameters", out var parameters) &&
                parameters.TryGetProperty("retry_after", out var delay) && delay.TryGetInt32(out var seconds))
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(seconds, 1, 300)), ct);
            }
        }

        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        if (!json.GetProperty("ok").GetBoolean())
        {
            throw new HttpRequestException();
        }

        return json;
    }
}
