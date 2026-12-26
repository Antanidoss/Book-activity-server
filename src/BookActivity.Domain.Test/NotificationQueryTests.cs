using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;

namespace BookActivity.Domain.Test;

public class NotificationQueryTests : BaseTest
{
    [Test]
    public async Task InboxCountsAndPagesOnlyTheRecipientsNotificationsWithoutLoadingAvatarBytes()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var other = new AppUser("Sender", "sender@example.org") { AvatarImage = [1, 2, 3] };
            db.Users.Add(other);
            db.Notifications.AddRange(
                new Notification("hidden", other.Id, _currentUser.Id),
                new Notification("avatar", _currentUser.Id, other.Id),
                new Notification("no avatar", _currentUser.Id, _currentUser.Id),
                new Notification("system", _currentUser.Id));
            await db.SaveChangesAsync();

            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            using (var sql = new SqlCapture(db.Database.GetDbConnection().Database))
            {
                var count = await executor.ExecuteAsync("{ notifications: notificationInbox { totalCount } }");
                using var result = JsonDocument.Parse(count.ToJson());
                Assert.That(result.RootElement.GetProperty("data").GetProperty("notifications")
                    .GetProperty("totalCount").GetInt32(), Is.EqualTo(3), count.ToJson());
                Assert.That(sql.Commands, Has.Count.EqualTo(1), string.Join('\n', sql.Commands));
                Assert.That(sql.Commands[0], Does.Not.Contain("AvatarImage").And.Not.Contain("Description"));
            }

            using var capture = new SqlCapture(db.Database.GetDbConnection().Database);
            var response = await executor.ExecuteAsync("""
                { notifications: notificationInbox(skip: 0, take: 20) {
                    totalCount items { id description fromUser { id avatarUrl } }
                } }
                """);
            using var json = JsonDocument.Parse(response.ToJson());
            Assert.That(json.RootElement.TryGetProperty("errors", out _), Is.False, response.ToJson());
            var inbox = json.RootElement.GetProperty("data").GetProperty("notifications");
            Assert.That(inbox.GetProperty("totalCount").GetInt32(), Is.EqualTo(3));
            var items = inbox.GetProperty("items").EnumerateArray()
                .ToDictionary(
                    item => item.GetProperty("description").GetString(),
                    item => item.GetProperty("fromUser"));
            Assert.That(items["avatar"].GetProperty("avatarUrl").GetString(),
                Is.EqualTo($"/userNotification/{other.Id}/avatar"));
            Assert.That(items["no avatar"].GetProperty("avatarUrl").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(items["system"].ValueKind, Is.EqualTo(JsonValueKind.Null));
            var sqlText = string.Join('\n', capture.Commands);
            Assert.That(sqlText, Does.Contain("\"AvatarImage\" IS NULL").And.Not.Contain("PasswordHash"));

            var page = await executor.ExecuteAsync("""
                { notificationInbox(skip: 1, take: 1) { totalCount items { id } } }
                """);
            using var next = JsonDocument.Parse(page.ToJson());
            var slice = next.RootElement.GetProperty("data").GetProperty("notificationInbox");
            Assert.That(slice.GetProperty("totalCount").GetInt32(), Is.EqualTo(3));
            Assert.That(slice.GetProperty("items").GetArrayLength(), Is.EqualTo(1));
            Assert.That(slice.GetProperty("items")[0].GetProperty("id").GetString(),
                Is.EqualTo(inbox.GetProperty("items")[1].GetProperty("id").GetString()));
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task NotificationsReturnSenderAvatar(bool hasAvatar)
    {
        await WithServicesAsync(async (services, db) =>
        {
            db.Users.Single(u => u.Id == _currentUser.Id).AvatarImage = hasAvatar ? new byte[] { 1, 2, 3 } : null;
            db.Notifications.Add(new Notification("update", _currentUser.Id, _currentUser.Id));
            await db.SaveChangesAsync();

            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            var response = await executor.ExecuteAsync("{ notifications(skip: 0, take: 20, order: [{ timeOfCreation: DESC }, { id: ASC }]) { totalCount items { id description fromUser { id avatarDataBase64 } } } }");
            using var json = JsonDocument.Parse(response.ToJson());
            Assert.That(json.RootElement.TryGetProperty("errors", out _), Is.False, response.ToJson());
            var sender = json.RootElement.GetProperty("data").GetProperty("notifications").GetProperty("items")[0].GetProperty("fromUser");
            Assert.That(sender.GetProperty("avatarDataBase64").GetString(), Is.EqualTo(hasAvatar ? "AQID" : null));
        });
    }
}
