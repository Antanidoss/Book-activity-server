using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;

namespace BookActivity.Domain.Test;

public class NotificationQueryTests : BaseTest
{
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
