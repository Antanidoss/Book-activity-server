using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using SkiaSharp;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    [Test]
    public async Task ReadingStoryRequiresTelegramAndOnlySharesThePngForFiveMinutes()
    {
        const string path = "/api/diary/month/story";
        var clock = new Mock<TimeProvider>();
        var now = DateTimeOffset.UtcNow;
        clock.Setup(c => c.GetUtcNow()).Returns(() => now);

        await WithApi(async (client, _) =>
        {
            async Task<HttpResponseMessage> Upload(byte[] bytes)
            {
                using var form = new MultipartFormDataContent { { new ByteArrayContent(bytes), "image", "card.png" } };
                return await client.PostAsync(path, form);
            }

            using var card = new SKBitmap(1080, 1920);
            card.Erase(SKColors.Teal);
            using var png = card.Encode(SKEncodedImageFormat.Png, 100);
            var bytes = png.ToArray();
            Assert.That((await Upload(bytes)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            await Login(client);
            Assert.That((await Upload(bytes)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

            client.DefaultRequestHeaders.Remove("Cookie");
            using var session = await client.PostAsJsonAsync(TelegramPath + "login", new
            {
                initData = SignedLaunch(5371),
                createAccount = true
            });
            session.EnsureSuccessStatusCode();
            var cookie = session.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(SessionCookiePrefix));
            client.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
            Assert.That((await Upload(bytes[..60])).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            using var small = new SKBitmap(32, 32);
            using var icon = small.Encode(SKEncodedImageFormat.Png, 100);
            Assert.That((await Upload(icon.ToArray())).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            using var response = await Upload(bytes);
            response.EnsureSuccessStatusCode();
            var key = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("key").GetGuid();

            client.DefaultRequestHeaders.Clear();
            var url = path + ".png?key=" + key;
            using var image = await client.GetAsync(url);
            image.EnsureSuccessStatusCode();
            Assert.That(image.Headers.CacheControl?.NoStore, Is.True);
            Assert.That(image.Content.Headers.ContentType?.MediaType, Is.EqualTo("image/png"));
            using var result = SKBitmap.Decode(await image.Content.ReadAsByteArrayAsync());
            Assert.That(result.GetPixel(20, 20), Is.EqualTo(SKColors.Teal));
            Assert.That((await client.GetAsync(path + ".png?key=" + Guid.NewGuid())).StatusCode,
                Is.EqualTo(HttpStatusCode.NotFound));
            now = now.AddMinutes(5);
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        }, web =>
        {
            TelegramHost(web);
            web.ConfigureServices(services => services.AddSingleton(clock.Object));
        });
    }
}
