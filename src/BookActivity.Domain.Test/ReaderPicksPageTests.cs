using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;

namespace BookActivity.Domain.Test;

public class ReaderPicksPageTests : BaseTest
{
    private const string Page = """
        query ReaderPicks {
            readerPicksPage {
                readers { ...ReaderFields }
                sections { kind items {
                    readerId match commonCount similarRatings mutualCount sharedCategory
                    books { book { id title coverUrl openLibraryCoverId } grade myGrade }
                    progress myProgress
                } }
            }
        }
        fragment ReaderFields on AppUser {
            id userName firstName lastName avatarDataBase64 isSubscribed
            subscribersCount completedBookCount bookOpinionCount
        }
        """;

    private static async Task<JToken> Query(IServiceProvider services, string query)
    {
        var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
        var response = await executor.ExecuteAsync(query);
        var error = response.ExpectOperationResult().Errors?.FirstOrDefault()?.Exception;
        var result = JObject.Parse(response.ToJson());
        Assert.That(result["errors"], Is.Null, error?.ToString() ?? result["errors"]?.ToString());
        return result["data"].First.First;
    }

    [Test]
    public async Task RepeatedCardsShareOnePublicReaderAndLegacyCardsKeepTheirAvatars()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var me = _currentUser.Id;
            var followed = new AppUser("friend", "friend@example.com");
            var reader = new AppUser("reader", [1, 2, 3], "reader@example.com") { Description = "Bio" };
            reader.FavoriteCategories.Add(new Category("Fiction"));
            db.Users.AddRange(followed, reader);
            db.Subscriptions.AddRange(new Subscription(me, followed.Id), new Subscription(followed.Id, reader.Id));
            var book = new Book("Current", "Story", [], []);
            db.Books.Add(book);
            foreach (var id in new[] { me, followed.Id, reader.Id })
            {
                db.ActiveBooks.Add(new ActiveBook(book.Id, id) { ReadingFraction = .4 });
            }

            await db.SaveChangesAsync();

            using var sql = new SqlCapture(db.Database.GetDbConnection().Database);
            var page = await Query(services, Page);
            var profiles = sql.Commands.Single(command => command.Contains("AvatarImage"));
            Assert.That(profiles, Does.Not.Contain("PasswordHash").And.Not.Contain("FavoriteCategoriesId"));
            Assert.That(sql.Commands.Any(command => command.Contains("\"StyleScores\"")), Is.False);
            var books = sql.Commands.Single(command => command.Contains("OpenLibraryCoverId"));
            Assert.That(books, Does.Not.Contain("BookAuthors").And.Not.Contain("\"Description\""));

            var profile = page["readers"].Single();
            Assert.That((Guid)profile["id"], Is.EqualTo(reader.Id));
            Assert.That((string)profile["avatarDataBase64"], Is.EqualTo("AQID"));
            Assert.That((int)profile["subscribersCount"], Is.EqualTo(1));
            var sections = page["sections"].ToDictionary(s => (string)s["kind"], s => s["items"].Single());
            Assert.That(sections.Keys, Is.EquivalentTo(new[] { "TOGETHER", "CIRCLE" }));
            Assert.That(sections.Values.Select(i => (Guid)i["readerId"]), Is.All.EqualTo(reader.Id));
            Assert.That((int)sections["CIRCLE"]["mutualCount"], Is.EqualTo(1));
            var together = sections["TOGETHER"];
            Assert.That((int)together["progress"], Is.EqualTo(40));
            Assert.That((string)together["books"][0]["book"]["coverUrl"],
                Does.StartWith($"/api/books/{book.Id}/cover?v="));

            var details = await Query(services, """
                { readerPicksPage {
                    readers { favoriteCategories { title } }
                    sections { items { books { book { description } } } }
                } }
                """);
            Assert.That((string)details["readers"].Single()["favoriteCategories"].Single()["title"],
                Is.EqualTo("Fiction"));
            var example = details["sections"].SelectMany(s => s["items"]).SelectMany(i => i["books"]).Single();
            Assert.That((string)example["book"]["description"], Is.EqualTo("Story"));

            var legacy = await Query(services, """
                { readerPicks { items { reader { avatarDataBase64 description favoriteCategories { title } } } } }
                """);
            Assert.That(legacy.Count(), Is.EqualTo(2));
            foreach (var section in legacy)
            {
                var user = section["items"].Single()["reader"];
                Assert.That((string)user["avatarDataBase64"], Is.EqualTo("AQID"));
                Assert.That((string)user["description"], Is.EqualTo("Bio"));
                Assert.That((string)user["favoriteCategories"].Single()["title"], Is.EqualTo("Fiction"));
            }
        });
    }

    [TestCase(null)]
    [TestCase("TOGETHER")]
    [TestCase("CIRCLE")]
    public async Task NoTasteSignalsSkipCandidateSearchButKeepIndependentSections(string section)
    {
        await WithServicesAsync(async (services, db) =>
        {
            var reader = new AppUser("reader", "reader@example.com");
            db.Users.Add(reader);
            if (section == "TOGETHER")
            {
                var book = new Book("Current", "", [], []);
                db.Books.Add(book);
                db.ActiveBooks.AddRange(new ActiveBook(book.Id, _currentUser.Id), new ActiveBook(book.Id, reader.Id));
            }
            else if (section == "CIRCLE")
            {
                var friend = new AppUser("friend", "friend@example.com");
                db.Users.Add(friend);
                db.Subscriptions.AddRange(new Subscription(_currentUser.Id, friend.Id),
                    new Subscription(friend.Id, reader.Id));
            }

            await db.SaveChangesAsync();
            using var sql = new SqlCapture(db.Database.GetDbConnection().Database);
            var page = await Query(services, Page);
            Assert.That(page["sections"].Select(s => (string)s["kind"]),
                Is.EqualTo(section == null ? Array.Empty<string>() : new[] { section }));
            Assert.That(sql.Commands, Has.None.Contains("book_author"));
        });
    }

    [Test]
    public async Task GuestsHaveNoReaderProfilesOrSections()
    {
        _currentUser = null;
        await WithServicesAsync(async (services, _) =>
        {
            var page = await Query(services, Page);
            Assert.That(page["readers"], Is.Empty);
            Assert.That(page["sections"], Is.Empty);
        });
    }
}
