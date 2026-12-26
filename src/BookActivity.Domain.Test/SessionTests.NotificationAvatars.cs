using System.Net;
using System.Net.Http.Json;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    [Test]
    public async Task NotificationAvatarRevalidatesContentAndRecipientAccess()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var directory = Path.Combine(AppContext.BaseDirectory, "PostImages");
            var jpeg = await File.ReadAllBytesAsync(Path.Combine(directory, "grayscale.jpg"));
            var sender = new AppUser("Sender", jpeg, "sender@example.org");
            db.Users.Add(sender);
            db.Notifications.Add(new Notification("other recipient", sender.Id, sender.Id));
            await db.SaveChangesAsync();

            var url = $"/userNotification/{sender.Id}/avatar";
            var guest = await client.PostAsJsonAsync("/graphql", new
            {
                query = "{ notificationInbox { totalCount } }"
            });
            Assert.That(await guest.Content.ReadAsStringAsync(), Does.Contain("UNAUTHENTICATED"));
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            await Login(client);
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            var notice = new Notification("private", _currentUser.Id, sender.Id);
            db.Notifications.Add(notice);
            await db.SaveChangesAsync();
            using var first = await client.GetAsync(url);
            Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await first.Content.ReadAsByteArrayAsync(), Is.EqualTo(jpeg));
            Assert.That(first.Content.Headers.ContentType.MediaType, Is.EqualTo("image/jpeg"));
            Assert.That(first.Headers.GetValues("Cross-Origin-Resource-Policy"), Does.Contain("same-origin"));
            Assert.That(first.Headers.CacheControl.Private, Is.True);
            Assert.That(first.Headers.CacheControl.NoCache, Is.True);
            Assert.That(first.Headers.ETag, Is.Not.Null);
            client.DefaultRequestHeaders.IfNoneMatch.Add(first.Headers.ETag);
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.NotModified));

            sender.AvatarImage = await File.ReadAllBytesAsync(Path.Combine(directory, "6000x4200.png"));
            await db.SaveChangesAsync();
            using var changed = await client.GetAsync(url);
            Assert.That(changed.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(changed.Content.Headers.ContentType.MediaType, Is.EqualTo("image/png"));
            Assert.That(changed.Headers.ETag, Is.Not.EqualTo(first.Headers.ETag));

            sender.AvatarImage = "<svg onload='alert(1)'/>"u8.ToArray();
            await db.SaveChangesAsync();
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            sender.AvatarImage = jpeg;
            db.Notifications.Remove(notice);
            await db.SaveChangesAsync();
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
    }
}
