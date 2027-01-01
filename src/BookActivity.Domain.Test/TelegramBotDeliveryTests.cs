using System.Net;
using BookActivity.Api.Telegram;
using BookActivity.Common.Test;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace BookActivity.Domain.Test;

public class TelegramBotDeliveryTests : BaseTest
{
    private static readonly DateTime Monday = new(2026, 12, 28, 0, 0, 0, DateTimeKind.Utc);
    private static readonly TimeProvider Clock = Mock.Of<TimeProvider>(
        clock => clock.GetUtcNow() == new DateTimeOffset(Monday.AddHours(17)));

    private TelegramPreferences Link(IDbContext db, string chat = "12345678901")
    {
        db.UserLogins.Add(new IdentityUserLogin<Guid>
        {
            UserId = _currentUser.Id,
            LoginProvider = "Telegram",
            ProviderKey = chat
        });
        var settings = new TelegramPreferences { UserId = _currentUser.Id, NotificationsSinceUtc = Monday };
        db.TelegramPreferences.Add(settings);
        return settings;
    }

    [Test]
    public async Task SendsOnlyCommittedSocialEventsAfterOptInAndAdvancesOnlyOnSuccess()
    {
        await WithServicesAsync(async (_, db) =>
        {
            using var api = new TelegramBackchannel();
            using var bot = api.CreateBot();
            var jobs = new TelegramWorker(db, bot, api.Storage, Clock);
            var settings = Link(db);
            var actor = new AppUser("Author", "author@example.test");
            db.Users.Add(actor);
            await db.SaveChangesAsync();
            var post = Guid.NewGuid();
            db.Notifications.AddRange(
                new Notification("Old has subscribed to you", settings.UserId, actor.Id)
                {
                    TimeOfCreation = Monday.AddMinutes(-1)
                },
                new Notification("system", settings.UserId) { TimeOfCreation = Monday.AddMinutes(3) },
                new Notification($$"""social:{"kind":"reply","postId":"{{post}}","text":"private comment"}""",
                    settings.UserId, actor.Id)
                {
                    TimeOfCreation = Monday.AddMinutes(1)
                });
            await db.SaveChangesAsync();
            await jobs.NotificationsAsync(default);
            Assert.That(api.Messages, Is.Empty);

            settings.Notifications = true;
            await db.SaveChangesAsync();
            api.Status = HttpStatusCode.BadGateway;
            await jobs.NotificationsAsync(default);
            Assert.That(await db.TelegramPreferences.AsNoTracking().Select(x => x.LastNotificationUtc).SingleAsync(),
                Is.Null);

            api.Status = HttpStatusCode.OK;
            await jobs.NotificationsAsync(default);
            await jobs.NotificationsAsync(default);
            Assert.That(api.Messages, Has.Count.EqualTo(2));
            Assert.That(api.Messages[1].GetProperty("chat_id").GetInt64(), Is.EqualTo(12345678901L));
            Assert.That(api.Messages[1].GetProperty("text").GetString(), Does.Not.Contain("private comment"));
            Assert.That(api.Link(1), Does.EndWith($"post_{post}"));

            db.Notifications.Add(new Notification("Author has subscribed to you", settings.UserId, actor.Id)
            {
                TimeOfCreation = Monday.AddMinutes(2)
            });
            await jobs.NotificationsAsync(default);
            Assert.That(api.Messages, Has.Count.EqualTo(2));
            await db.SaveChangesAsync();
            await jobs.NotificationsAsync(default);
            Assert.That(api.Link(2), Does.EndWith($"profile_{actor.Id}"));

            for (var i = 0; i < 2; i++)
            {
                db.Notifications.Add(new Notification("Author has subscribed to you", settings.UserId, actor.Id)
                {
                    TimeOfCreation = Monday.AddMinutes(4)
                });
            }

            await db.SaveChangesAsync();
            await jobs.NotificationsAsync(default);
            await jobs.NotificationsAsync(default);
            Assert.That(api.Messages, Has.Count.EqualTo(4));
            Assert.That(api.Messages[3].GetProperty("text").GetString(), Does.Contain("2"));
            Assert.That(api.Link(3), Does.EndWith("=feed"));
        });
    }

    [Test]
    public async Task ReminderAndPreviousWeekUseSeparateConsentAndSurviveARerun()
    {
        await WithServicesAsync(async (_, db) =>
        {
            using var api = new TelegramBackchannel();
            using var bot = api.CreateBot();
            var jobs = new TelegramWorker(db, bot, api.Storage, Clock);
            var settings = Link(db);
            settings.Reminders = true;
            var book = await DbDataCreator.CreateBookAsync(db);
            var active = new ActiveBook(book.Id, settings.UserId);
            db.ActiveBooks.Add(active);
            foreach (var day in new[] { -8, -7, -7, -4, -1, 0 })
            {
                db.ReadingEvents.Add(new ReadingEvent
                {
                    BookId = book.Id,
                    ActiveBookId = active.Id,
                    UserId = settings.UserId,
                    Timestamp = Monday.AddDays(day),
                    Pages = 2,
                    ProgressDelta = day == -4 ? 0 : .1
                });
            }

            await db.SaveChangesAsync();
            await jobs.WeeklyAsync(default);
            await jobs.RemindersAsync(default);
            await jobs.RemindersAsync(default);
            Assert.That(api.Messages, Has.Count.EqualTo(1));
            Assert.That(api.Link(0), Does.EndWith("=reading"));

            settings.Weekly = true;
            await db.SaveChangesAsync();
            await jobs.WeeklyAsync(default);
            await jobs.WeeklyAsync(default);
            Assert.That(api.Messages, Has.Count.EqualTo(2));
            var stats = api.Messages[1].GetProperty("text").GetString();
            Assert.That(stats, Does.Contain("Дней чтения: 2").And.Contain("Страниц: 6"));
            Assert.That(api.Link(1), Does.EndWith($"profile_{settings.UserId}"));
        });
    }

    [TestCase("-100123456")]
    [TestCase("@book_activity")]
    [TestCase("0")]
    public async Task NeverDeliversPrivateMessagesToChannelOrInvalidLogin(string chat)
    {
        await WithServicesAsync(async (_, db) =>
        {
            using var api = new TelegramBackchannel();
            using var bot = api.CreateBot();
            Link(db, chat).Reminders = true;
            await db.SaveChangesAsync();
            await new TelegramWorker(db, bot, api.Storage, Clock).RemindersAsync(default);
            Assert.That(api.Messages, Is.Empty);
        });
    }

    [Test]
    public async Task PublicBookRequiresExplicitOptInAndIsPublishedOncePerDay()
    {
        await WithServicesAsync(async (_, db) =>
        {
            using var api = new TelegramBackchannel();
            using var bot = api.CreateBot();
            var book = await DbDataCreator.CreateBookAsync(db, title: "Читаем вместе");
            var jobs = new TelegramWorker(db, bot, api.Storage, Clock);
            await jobs.ChannelAsync(default);
            Assert.That(api.Messages, Is.Empty);
            api.Config["Telegram:PublishToChannel"] = "true";
            api.Status = HttpStatusCode.Forbidden;
            Assert.ThrowsAsync<InvalidOperationException>(() => jobs.ChannelAsync(default));
            api.Status = HttpStatusCode.OK;
            api.Messages.Clear();
            await jobs.ChannelAsync(default);
            await new TelegramWorker(db, bot, api.Storage, Clock).ChannelAsync(default);

            var message = api.Messages.Single();
            Assert.That(message.GetProperty("chat_id").GetString(), Is.EqualTo("@book_activity"));
            Assert.That(message.GetProperty("text").GetString(), Does.Contain(book.Title));
            Assert.That(api.Link(0), Does.EndWith($"book_{book.Id}"));
        });
    }
}
