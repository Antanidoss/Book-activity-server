using System.Net;
using BookActivity.Api.Telegram;
using BookActivity.Common.Test;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Initialization;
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
    public async Task ChannelRanksByAverageThenReadersAndOnlyRemembersSuccessfulPosts()
    {
        await WithServicesAsync(async (_, db) =>
        {
            using var api = new TelegramBackchannel();
            api.Config["Telegram:PublishToChannel"] = "true";
            using var bot = api.CreateBot();
            var day = Monday;
            var clock = new Mock<TimeProvider>();
            clock.Setup(c => c.GetUtcNow()).Returns(() => new DateTimeOffset(day));
            Task Publish() => new TelegramWorker(db, bot, api.Storage, clock.Object).ChannelAsync(default);

            await Publish();
            Assert.That(api.Messages, Is.Empty);

            var leader = new Book("Лидер", OpenLibraryCatalogImporter.MissingDescription, [], []);
            var popular = new Book("Читают", "Краткое описание", [], []);
            var other = new Book("Другой роман", new string('я', 358) + "📖конец", [], []);
            db.Books.AddRange(leader, popular, other);
            db.BookOpinions.AddRange(new BookOpinion(5, "private", _currentUser.Id, leader.Id),
                new BookOpinion(4, "private", _currentUser.Id, popular.Id),
                new BookOpinion(4, "private", _currentUser.Id, other.Id));
            db.ActiveBooks.Add(new ActiveBook(popular.Id, _currentUser.Id));
            await db.SaveChangesAsync();

            api.Status = HttpStatusCode.BadGateway;
            Assert.ThrowsAsync<InvalidOperationException>(() => Publish());
            api.Status = HttpStatusCode.OK;
            api.Messages.Clear();
            foreach (var expected in new[] { leader, popular, other, leader, popular })
            {
                await Publish();
                await Publish();
                Assert.That(api.Link((day - Monday).Days), Does.EndWith($"book_{expected.Id}"));
                day = day.AddDays(1);
            }

            Assert.That(api.Messages, Has.Count.EqualTo(5));
            Assert.That(api.Messages[0].GetProperty("text").GetString(),
                Does.Not.Contain(OpenLibraryCatalogImporter.MissingDescription).And.Not.Contain("private"));
            Assert.That(api.Messages[2].GetProperty("text").GetString(), Does.EndWith(new string('я', 358) + "…"));
        });
    }

    [Test]
    public async Task ChannelBreaksTiesByDescriptionThenGenreAndExpiresHistoryAfterThirtyDays()
    {
        await WithServicesAsync(async (_, db) =>
        {
            using var api = new TelegramBackchannel();
            api.Config["Telegram:PublishToChannel"] = "true";
            using var bot = api.CreateBot();
            Task Publish(int day) => new TelegramWorker(db, bot, api.Storage, Mock.Of<TimeProvider>(
                c => c.GetUtcNow() == new DateTimeOffset(Monday.AddDays(day)))).ChannelAsync(default);

            var genre = await DbDataCreator.CreateCategoryAsync(db, "Детективы");
            var author = await DbDataCreator.CreateAuthorAsync(db, "Анна", "Лесная");
            const string intro = "Утром в закрытой библиотеке находят письмо без подписи. ";
            var leader = await DbDataCreator.CreateBookAsync(db, "Письмо", string.Concat(Enumerable.Repeat(intro, 20)),
                [author.Id], [genre.Id]);
            var reader = new AppUser("reader", "reader@example.com");
            db.Users.Add(reader);
            db.BookOpinions.AddRange(new BookOpinion(4, "private", _currentUser.Id, leader.Id),
                new BookOpinion(5, "private", reader.Id, leader.Id));
            var same = await DbDataCreator.CreateBookAsync(db, "Архив", intro + intro, categoryIds: [genre.Id]);
            var fresh = await DbDataCreator.CreateBookAsync(db, "Море", intro + intro);
            await DbDataCreator.CreateBookAsync(db, "Без описания", OpenLibraryCatalogImporter.LegacyMissingDescription,
                categoryIds: [genre.Id]);

            await Publish(0);
            var message = api.Messages.Single();
            var text = message.GetProperty("text").GetString();
            Assert.That(text, Does.Contain("Книга дня").And.Contain("«Письмо»").And.Contain("Анна Лесная")
                .And.Contain("Детективы").And.Contain("4,5").And.Contain(intro.Trim()).And.EndWith("…"));
            Assert.That(text.Length, Is.LessThan(600));
            var button = message.GetProperty("reply_markup").GetProperty("inline_keyboard")[0][0];
            Assert.That(button.GetProperty("text").GetString(), Is.EqualTo("Открыть книгу"));
            Assert.That(api.Link(0), Does.EndWith($"book_{leader.Id}"));

            await Publish(1);
            Assert.That(api.Link(1), Does.EndWith($"book_{fresh.Id}"));
            Assert.That(api.Messages[1].GetProperty("text").GetString(), Does.Not.Contain("⭐"));
            await Publish(30);
            Assert.That(api.Link(2), Does.EndWith($"book_{same.Id}"));
            await Publish(31);
            Assert.That(api.Link(3), Does.EndWith($"book_{leader.Id}"));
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
