using BookActivity.Domain.Achievements;
using BookActivity.Domain.Commands.Feed;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    [Test]
    public async Task PublicShowcaseCanOnlyBeEditedByItsOwner()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var sender = scope.ServiceProvider.GetRequiredService<ISender>();
            var other = new AppUser("Other", "reader@example.test");
            db.Users.Add(other);
            await db.SaveChangesAsync();
            foreach (var owner in new[] { _currentUser.Id, other.Id })
                Assert.That(await sender.Send(new CreatePost(owner, "Post", null, """[{"text":"Essay"}]""")),
                    Is.EqualTo(PostError.None));

            var route = $"/api/achievements/{other.Id}";
            var publicProfile = await client.GetFromJsonAsync<ProfileAchievements>(route);
            Assert.That(publicProfile.FeaturedIds, Is.EqualTo(new[] { "posts-1" }));
            var body = new
            {
                ids = Array.Empty<string>(),
                userId = other.Id
            };
            const string edit = "/api/achievements/featured";
            Assert.That((await client.PutAsJsonAsync(edit, body)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

            await Login(client);
            using var saved = await client.PutAsJsonAsync(edit, body);
            saved.EnsureSuccessStatusCode();
            Assert.That((await saved.Content.ReadFromJsonAsync<ProfileAchievements>()).FeaturedIds, Is.Empty);
            var theirProfile = await client.GetFromJsonAsync<ProfileAchievements>(route);
            Assert.That(theirProfile.FeaturedIds, Is.EqualTo(new[] { "posts-1" }));

            using var invalid = await client.PutAsJsonAsync(edit, new
            {
                ids = new[] { "posts-100" }
            });
            Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That((await invalid.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errorCode").GetInt32(),
                Is.EqualTo(4010));
            using var missing = await client.GetAsync($"/api/achievements/{Guid.NewGuid()}");
            Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
    }
}
