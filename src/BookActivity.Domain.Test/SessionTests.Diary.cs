using BookActivity.Domain.Diary;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    [Test]
    public async Task DiaryRequiresLoginAndReturnsLocalizedErrorCodes()
    {
        const string url = "/api/diary";
        await WithApi(async (client, _) =>
        {
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            await Login(client);
            var input = new GoalsInput(null, 5, null, null, "UTC");
            var saved = await client.PutAsJsonAsync(url + "/goals", input);
            saved.EnsureSuccessStatusCode();
            var result = await client.GetFromJsonAsync<JsonElement>(url);
            Assert.That(result.GetProperty("goals").GetProperty("minutes").GetInt32(), Is.EqualTo(5));
            Assert.That(result.GetProperty("goals").GetProperty("days").ValueKind, Is.EqualTo(JsonValueKind.Null));
            var book = $"{url}/{Guid.NewGuid()}";
            var responses = new[]
            {
                await client.PutAsJsonAsync(url + "/goals", input with { Minutes = -1 }),
                await client.PostAsJsonAsync(book + "/reread", 1),
                await client.PutAsJsonAsync(book + "/deadline", new DeadlineInput(1, null))
            };
            for (var index = 0; index < responses.Length; index++)
            {
                var error = await responses[index].Content.ReadFromJsonAsync<JsonElement>();
                Assert.That(error.GetProperty("errorCode").GetInt32(), Is.EqualTo(4201 + index));
            }
        });
    }
}
