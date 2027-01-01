using System.Net;

namespace BookActivity.Domain.Test;

public class TelegramBotTests
{
    [Test]
    public async Task OnlyPrivateStartFromTheSameUserGetsWelcomeAndRestartResumesAfterLastUpdate()
    {
        using var api = new TelegramBackchannel
        {
            Updates = """
                [
                  {"update_id":1,"message":{"chat":{"id":-1,"type":"group"},"from":{"id":1},"text":"/start"}},
                  {"update_id":2,"message":{"chat":{"id":2,"type":"private"},"from":{"id":1},"text":"/start"}},
                  {"update_id":3,"message":{"chat":{"id":3,"type":"private"},"from":{"id":3},"text":"/startled"}},
                  {"update_id":4,"message":{"chat":{"id":4,"type":"private"},"from":{"id":4},"text":"/start payload"}},
                  {"update_id":5,"channel_post":{"text":"/start"}},
                  {"update_id":6,"message":{"chat":{"id":-6,"type":"private"},"from":{"id":-6},"text":"/start"}},
                  {"update_id":7,"message":{"chat":{"type":"private"},"from":{},"text":"/start"}}
                ]
                """
        };
        using var first = api.CreateBot();
        await first.PollAsync(default);
        using var second = api.CreateBot();
        await second.PollAsync(default);

        Assert.That(api.Offsets, Is.EqualTo(new[] { 0L, 8L }));
        Assert.That(api.Messages, Has.Count.EqualTo(1));
        Assert.That(api.Messages.Single().GetProperty("chat_id").GetInt64(), Is.EqualTo(4));
        Assert.That(api.Link(0), Is.EqualTo("https://t.me/BookActivityBot?startapp=feed"));
        Assert.That(api.Link(0, 1), Is.EqualTo("https://t.me/book_activity"));
        Assert.That(api.Link(0, 2), Does.EndWith("=settings"));
    }

    [Test]
    public async Task ATemporaryFailureDoesNotAcknowledgeAnUndeliveredWelcome()
    {
        using var api = new TelegramBackchannel
        {
            Status = HttpStatusCode.BadGateway,
            Updates = """
                [{"update_id":9,"message":{"chat":{"id":7,"type":"private"},"from":{"id":7},"text":"/start"}}]
                """
        };
        using var bot = api.CreateBot();
        await bot.PollAsync(default);
        api.Status = HttpStatusCode.OK;
        await bot.PollAsync(default);
        api.Updates = "[]";
        await bot.PollAsync(default);
        Assert.That(api.Offsets, Is.EqualTo(new[] { 0L, 0L, 10L }));
    }
}
