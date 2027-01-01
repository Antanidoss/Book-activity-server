using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookActivity.Domain.Models;
using BookActivity.Shared.Constants;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    private const string Stories = "/api/stories";
    private const string AdminStories = "/api/admin/stories";
    private const string StoryImagePrefix = "data:image/jpeg;base64,";

    private static async Task<HttpClient> StoryAdmin(HttpClient reader, IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
        var admin = new AppUser("Editor", "editor@example.test");
        const string password = "ValidPassword123!";
        await users.CreateAsync(admin, password);
        await roles.CreateAsync(new AppRole { Name = RoleNamesConstants.Admin });
        await users.AddToRoleAsync(admin, RoleNamesConstants.Admin);

        var client = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = reader.BaseAddress };
        client.DefaultRequestHeaders.Add("Origin", "http://localhost:3000");
        var response = await client.PostAsJsonAsync("/user/authentication", new
        {
            email = admin.Email,
            password
        });
        client.DefaultRequestHeaders.Add("Cookie", response.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);

        return client;
    }

    private static async Task AssertStoryError(HttpResponseMessage response, HttpStatusCode status, int code)
    {
        Assert.That(response.StatusCode, Is.EqualTo(status));
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.That(body.GetProperty("errorCode").GetInt32(), Is.EqualTo(code));
    }

    [Test]
    public async Task StoriesEnforceVisibilityVersioningAndUnpublishing()
    {
        await WithApi(async (reader, services) =>
        {
            var id = Guid.NewGuid();
            var path = $"{AdminStories}/{id}";
            var detail = $"{Stories}/{id}";
            var draft = new
            {
                title = "",
                theme = 0,
                target = 0,
                startsAt = (DateTime?)null,
                endsAt = (DateTime?)null,
                slides = new[] { new { title = (string)null, text = "" } },
                version = 0
            };
            using var guest = new HttpClient { BaseAddress = reader.BaseAddress };
            guest.DefaultRequestHeaders.Add("Origin", "http://localhost:3000");
            Assert.That(await guest.GetFromJsonAsync<JsonElement[]>(Stories), Is.Empty);
            Assert.That((await guest.GetAsync(AdminStories)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await guest.PutAsJsonAsync(path, draft)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            await Login(reader);
            Assert.That((await reader.GetAsync(AdminStories)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That((await reader.GetAsync(path)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That((await reader.PutAsJsonAsync(path, draft)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

            using var admin = await StoryAdmin(reader, services);
            async Task Save(Guid story, object data, int expected)
            {
                var result = await admin.PutAsJsonAsync($"{AdminStories}/{story}", data);
                result.EnsureSuccessStatusCode();
                var json = await result.Content.ReadFromJsonAsync<JsonElement>();
                Assert.That(json.GetProperty("version").GetInt32(), Is.EqualTo(expected));
            }

            await Save(id, draft, 1);
            await AssertStoryError(await guest.GetAsync(detail), HttpStatusCode.NotFound, 4302);
            var saved = await admin.GetFromJsonAsync<JsonElement>(path);
            Assert.That(saved.GetProperty("version").GetInt32(), Is.EqualTo(1));
            Assert.That(saved.GetProperty("slides")[0].GetProperty("title").GetString(), Is.EqualTo(""));
            Assert.That(saved.GetProperty("startsAt").ValueKind, Is.EqualTo(JsonValueKind.Null));
            await AssertStoryError(await reader.GetAsync(detail), HttpStatusCode.NotFound, 4302);
            var view = new
            {
                @event = "view"
            };
            await AssertStoryError(await reader.PostAsJsonAsync($"{detail}/events", view),
                HttpStatusCode.NotFound, 4302);

            var now = DateTime.UtcNow;
            var active = draft with
            {
                title = "New feature",
                startsAt = now.AddHours(-1),
                endsAt = now.AddDays(1),
                slides = [new { title = "Slide", text = "Body" }],
                version = 1
            };
            var results = await Task.WhenAll(admin.PutAsJsonAsync(path, active), admin.PutAsJsonAsync(path, active));
            Assert.That(results.Count(r => r.IsSuccessStatusCode), Is.EqualTo(1));
            await AssertStoryError(results.Single(r => !r.IsSuccessStatusCode), HttpStatusCode.Conflict, 4303);
            await AssertStoryError(await admin.PutAsJsonAsync(path, draft), HttpStatusCode.Conflict, 4303);
            var expired = Guid.NewGuid();
            var future = Guid.NewGuid();
            await Save(expired, active with
            {
                startsAt = now.AddDays(-2),
                endsAt = now.AddDays(-1),
                version = 0
            }, 1);
            await Save(future, active with
            {
                startsAt = now.AddHours(1),
                version = 0
            }, 1);
            await Save(Guid.NewGuid(), draft, 1);
            var visible = (await guest.GetFromJsonAsync<JsonElement[]>(Stories)).Single();
            Assert.That(visible.GetProperty("id").GetGuid(), Is.EqualTo(id));
            Assert.That(visible.GetProperty("seen").GetBoolean(), Is.False);
            var published = await guest.GetFromJsonAsync<JsonElement>(detail);
            Assert.That(published.GetProperty("slides")[0].GetProperty("text").GetString(), Is.EqualTo("Body"));
            Assert.That(published.TryGetProperty("version", out _), Is.False);
            await AssertStoryError(await guest.GetAsync($"{Stories}/{expired}"), HttpStatusCode.NotFound, 4302);
            await AssertStoryError(await guest.GetAsync($"{Stories}/{future}"), HttpStatusCode.NotFound, 4302);
            Assert.That((await guest.GetAsync($"{Stories}?archive=true")).StatusCode,
                Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await guest.PostAsJsonAsync($"{detail}/events", view)).StatusCode,
                Is.EqualTo(HttpStatusCode.Unauthorized));

            var list = await reader.GetFromJsonAsync<JsonElement[]>(Stories);
            Assert.That(list.Single().GetProperty("id").GetGuid(), Is.EqualTo(id));
            Assert.That(list.Single().TryGetProperty("slides", out _), Is.False);
            var archive = await reader.GetFromJsonAsync<JsonElement[]>($"{Stories}?archive=true");
            Assert.That(archive.Select(s => s.GetProperty("id").GetGuid()), Is.EqualTo(new[] { id, expired }));
            var story = await reader.GetFromJsonAsync<JsonElement>($"{Stories}/{expired}");
            Assert.That(story.GetProperty("slides")[0].GetProperty("text").GetString(), Is.EqualTo("Body"));
            Assert.That(story.TryGetProperty("version", out _), Is.False);
            await AssertStoryError(await reader.GetAsync($"{Stories}/{future}"), HttpStatusCode.NotFound, 4302);
            await AssertStoryError(await reader.PostAsJsonAsync($"{Stories}/{future}/events", view),
                HttpStatusCode.NotFound, 4302);
            var click = new
            {
                @event = "click"
            };
            await AssertStoryError(await reader.PostAsJsonAsync($"{detail}/events", click),
                HttpStatusCode.BadRequest, 4301);
            Assert.That((await reader.PostAsJsonAsync($"{Stories}/{expired}/events", view)).StatusCode,
                Is.EqualTo(HttpStatusCode.NoContent));

            await Save(id, draft with
            {
                version = 2
            }, 3);
            await AssertStoryError(await guest.GetAsync(detail), HttpStatusCode.NotFound, 4302);
            Assert.That(await guest.GetFromJsonAsync<JsonElement[]>(Stories), Is.Empty);
            await AssertStoryError(await reader.GetAsync(detail), HttpStatusCode.NotFound, 4302);
            Assert.That(await reader.GetFromJsonAsync<JsonElement[]>(Stories), Is.Empty);
            var dashboard = await admin.GetFromJsonAsync<JsonElement[]>(AdminStories);
            Assert.That(dashboard, Has.Length.EqualTo(4));
            Assert.That(dashboard.Single(s => s.GetProperty("id").GetGuid() == id).GetProperty("views").GetInt32(),
                Is.Zero);
        });
    }

    [Test]
    public async Task StoriesCountUniqueReadersAcrossSessionsAndRacingEvents()
    {
        await WithApi(async (reader, services) =>
        {
            using var admin = await StoryAdmin(reader, services);
            await Login(reader);
            var id = Guid.NewGuid();
            var events = $"{Stories}/{id}/events";
            var input = new
            {
                title = "Release",
                theme = 3,
                target = 4,
                startsAt = DateTime.UtcNow.AddDays(-1),
                endsAt = DateTime.UtcNow.AddDays(1),
                slides = new[] { new { title = "Slide", text = "Body" } },
                version = 0
            };
            var url = $"{AdminStories}/{id}";
            var saves = await Task.WhenAll(admin.PutAsJsonAsync(url, input), admin.PutAsJsonAsync(url, input));
            Assert.That(saves.Select(r => r.StatusCode),
                Is.EquivalentTo(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }));

            async Task<bool> Seen(HttpClient client) =>
                (await client.GetFromJsonAsync<JsonElement[]>(Stories)).Single().GetProperty("seen").GetBoolean();

            Task<HttpResponseMessage> Track(string name) => reader.PostAsJsonAsync(events, new
            {
                @event = name
            });
            await AssertStoryError(await Track("share"), HttpStatusCode.BadRequest, 4301);
            (await Track("view")).EnsureSuccessStatusCode();
            Assert.That(await Seen(reader), Is.False);
            var responses = await Task.WhenAll(Track("click"), Track("view"), Track("click"));
            Assert.That(responses.Select(r => r.StatusCode), Is.All.EqualTo(HttpStatusCode.NoContent));
            reader.DefaultRequestHeaders.Remove("Cookie");
            await Login(reader);
            Assert.That(await Seen(reader), Is.True);
            Assert.That(await Seen(admin), Is.False);
            (await admin.PostAsJsonAsync(events, new
            {
                @event = "complete"
            })).EnsureSuccessStatusCode();
            (await Track("complete")).EnsureSuccessStatusCode();
            var summary = (await admin.GetFromJsonAsync<JsonElement[]>(AdminStories)).Single();
            Assert.That(summary.GetProperty("views").GetInt32(), Is.EqualTo(2));
            Assert.That(summary.GetProperty("completions").GetInt32(), Is.EqualTo(2));
            Assert.That(summary.GetProperty("clicks").GetInt32(), Is.EqualTo(1));
            Assert.That(summary.GetProperty("slideCount").GetInt32(), Is.EqualTo(1));
            Assert.That(summary.GetProperty("version").GetInt32(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task StoriesValidateSchedulesContentAndJpegDataBeforeSaving()
    {
        await WithApi(async (reader, services) =>
        {
            using var admin = await StoryAdmin(reader, services);
            var url = $"{AdminStories}/{Guid.NewGuid()}";
            var slide = new
            {
                title = "Slide",
                text = "Body",
                image = (string)null
            };
            var now = DateTime.UtcNow;
            var story = new
            {
                title = "Story",
                theme = 1,
                target = 1,
                startsAt = (DateTime?)now,
                endsAt = (DateTime?)now.AddDays(1),
                slides = new[] { slide },
                version = 0
            };
            var invalid = new[]
            {
                story with { startsAt = null }, story with { endsAt = null }, story with { endsAt = now },
                story with { startsAt = DateTime.SpecifyKind(now, DateTimeKind.Unspecified) },
                story with { title = "invalid\0" },
                story with { title = " " }, story with { title = new string('t', 23) },
                story with { theme = 4 }, story with { target = -1 }, story with { version = -1 },
                story with { slides = null }, story with { slides = [] }, story with { slides = [null] },
                story with { slides = Enumerable.Repeat(slide, 11).ToArray() },
                story with { slides = [slide with { title = " " }] },
                story with { slides = [slide with { title = new string('t', 66) }] },
                story with { slides = [slide with { text = null }] },
                story with { slides = [slide with { text = new string('t', 161) }] },
                story with { slides = [slide with { image = "https://example.org/test.jpg" }] },
                story with { slides = [slide with { image = StoryImagePrefix + "!" }] },
                story with { slides = [slide with { image = StoryImagePrefix + "/9j/2Q==" }] }
            };
            foreach (var input in invalid)
            {
                await AssertStoryError(await admin.PutAsJsonAsync(url, input), HttpStatusCode.BadRequest, 4301);
            }

            var jpeg = await CoverFixture("progressive.jpg");
            // JPEG allows fill bytes before the end marker.
            string Image(int size) => StoryImagePrefix + Convert.ToBase64String(
                [.. jpeg[..^2], .. Enumerable.Repeat((byte)0xff, size - jpeg.Length), 0xff, 0xd9]);

            var image = Image(350 * 1024);
            var oversized = Image(350 * 1024 + 1);
            var draft = story with
            {
                startsAt = null,
                endsAt = null,
                slides = [slide with { image = oversized }]
            };
            await AssertStoryError(await admin.PutAsJsonAsync(url, draft), HttpStatusCode.BadRequest, 4301);
            Assert.That(await admin.GetFromJsonAsync<JsonElement[]>(AdminStories), Is.Empty);
            var valid = story with
            {
                slides = [slide with { image = image }]
            };
            (await admin.PutAsJsonAsync(url, valid)).EnsureSuccessStatusCode();
            var saved = await admin.GetFromJsonAsync<JsonElement>(url);
            Assert.That(saved.GetProperty("slides")[0].GetProperty("image").GetString(), Is.EqualTo(image));
        });
    }
}
