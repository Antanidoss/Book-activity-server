using BookActivity.Domain.Diary;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    [Test]
    public async Task MonthlyCardRequiresLoginAndAValidMonthStart()
    {
        const string url = "/api/diary/month?month=";
        const string valid = url + "2026-12-01";
        await WithApi(async (client, _) =>
        {
            Assert.That((await client.GetAsync(valid)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            await Login(client);
            foreach (var date in new[] { "", "2026-12-02", "9999-12-01", "0001-01-01" })
            {
                Assert.That((await client.GetAsync(url + date)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            }

            var summary = await client.GetFromJsonAsync<JsonElement>(valid);
            Assert.That(summary.GetProperty("titles").GetArrayLength(), Is.Zero);
            Assert.That(summary.GetProperty("incompletePages").GetBoolean(), Is.False);
        });
    }

    [Test]
    public async Task DeviceZoneAndGoalSavesPreserveEachOther()
    {
        const string diary = "/api/diary";
        const string zone = diary + "/time-zone";
        const string goals = diary + "/goals";
        const string minsk = "Europe/Minsk";
        await WithApi(async (client, _) =>
        {
            var guest = await client.PutAsJsonAsync(zone, minsk);
            Assert.That(guest.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            await Login(client);

            async Task<GoalsInput> ReadGoals()
            {
                var summary = await client.GetFromJsonAsync<JsonElement>(diary);
                return summary.GetProperty("goals").Deserialize<GoalsInput>(JsonSerializerOptions.Web);
            }

            (await client.PutAsJsonAsync(zone, minsk)).EnsureSuccessStatusCode();
            Assert.That(await ReadGoals(), Is.EqualTo(new GoalsInput(null, null, null, null, minsk)));
            var legacy = new GoalsInput(10, 5, 3, 20, minsk);
            (await client.PutAsJsonAsync(goals, legacy)).EnsureSuccessStatusCode();
            (await client.PutAsJsonAsync(zone, "UTC")).EnsureSuccessStatusCode();
            Assert.That(await ReadGoals(), Is.EqualTo(legacy with
            {
                TimeZone = "UTC"
            }));

            var invalid = await client.PutAsJsonAsync(zone, "bad/zone");
            Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var error = await invalid.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(error.GetProperty("errorCode").GetInt32(), Is.EqualTo(4201));

            var draft = new
            {
                minutes = 7,
                days = (int?)null,
                books = 24
            };
            (await client.PutAsJsonAsync(goals, draft)).EnsureSuccessStatusCode();
            Assert.That(await ReadGoals(), Is.EqualTo(new GoalsInput(10, 7, null, 24, "UTC")));
        });
    }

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
            Assert.That(result.GetProperty("goalHistory").GetArrayLength(), Is.Zero);
            Assert.That(result.GetProperty("booksPerHour").ValueKind, Is.EqualTo(JsonValueKind.Null));
            var totals = await client.GetFromJsonAsync<JsonElement>(url + "?summary=true");
            Assert.That(totals.GetProperty("entries").GetArrayLength(), Is.Zero);
            var filter = url + "?activeBookIds=";
            (await client.GetAsync(filter + Guid.NewGuid())).EnsureSuccessStatusCode();
            Assert.That((await client.GetAsync(filter + Guid.Empty)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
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
