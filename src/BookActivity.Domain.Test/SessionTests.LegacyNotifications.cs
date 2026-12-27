using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    [Test]
    public async Task LegacyNotificationsReturnAllOrPageOnlyTheRecipientsIdAndDescription()
    {
        await WithApi(async (client, services) =>
        {
            const string url = "/userNotification/get";
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            await Login(client);
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var other = new AppUser("Other", "other@example.com");
            db.Users.Add(other);
            db.Notifications.Add(new Notification("private", other.Id, _currentUser.Id));
            var notices = Enumerable.Range(0, 23).Select(i => new Notification($"notice {i}", _currentUser.Id, other.Id)
            {
                TimeOfCreation = DateTime.UnixEpoch.AddDays(i % 2)
            }).ToArray();
            db.Notifications.AddRange(notices);
            await db.SaveChangesAsync();

            var expected = notices.OrderByDescending(n => n.TimeOfCreation).ThenBy(n => n.Id)
                .Select(n => (n.Id, n.Description)).ToArray();
            using var sql = new SqlCapture(db.Database.GetDbConnection().Database);
            async Task Check(string query, IEnumerable<(Guid, string)> items)
            {
                sql.Commands.Clear();
                var response = await client.GetFromJsonAsync<JsonElement[]>(url + query);
                Assert.That(response.Select(n => (n.GetProperty("id").GetGuid(), n.GetProperty("description").GetString())),
                    Is.EqualTo(items));
                Assert.That(response.Select(n => n.EnumerateObject().Count()), Is.All.EqualTo(2));
                var select = sql.Commands.Single(c => c.Contains("FROM notifications "));
                Assert.That(select.Split("FROM")[0].Trim(), Is.EqualTo("SELECT n.\"Id\", n.\"Description\""));
                Assert.That(select.Contains("LIMIT"), Is.EqualTo(query != ""));
            }

            await Check("", expected);
            await Check($"?take=20&userId={other.Id}", expected.Take(20));
            await Check("?skip=20&take=3", expected.Skip(20));
            await Check("?skip=1", expected.Skip(1).Take(20));
            await Check("?skip=23&take=1", []);
            foreach (var query in new[] { "take=0", "take=21", "skip=-1", "take=bad", "skip=", "take=" })
            {
                var invalid = await client.GetAsync($"{url}?{query}");
                Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), query);
            }
        });
    }
}
