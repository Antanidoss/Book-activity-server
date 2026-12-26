using BookActivity.Common.Test;
using BookActivity.Domain.Dna;
using BookActivity.Domain.Models;
using BookActivity.Shared.Constants;
using Microsoft.AspNetCore.Identity;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;

namespace BookActivity.Domain.Test;

public class ReaderDiscoveryTests : BaseTest
{
    private const string Picks = """
        { readerPicks { kind items {
            reader { ...ReaderFields favoriteCategories { title } }
            match commonCount similarRatings sharedCategory mutualCount progress myProgress
            books { book { id title coverUrl openLibraryCoverId bookAuthors { author { surname } } }
                grade myGrade }
        } } }
        fragment ReaderFields on AppUser {
            id userName firstName lastName subscribersCount isSubscribed avatarDataBase64
            completedBookCount bookOpinionCount
        }
        """;

    private static async Task<JToken> Query(IServiceProvider services, string query)
    {
        var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
        var response = await executor.ExecuteAsync(query);
        var error = response.ExpectOperationResult().Errors?.FirstOrDefault()?.Exception;
        Assert.That(error, Is.Null, error?.ToString());
        var result = JObject.Parse(response.ToJson());
        Assert.That(result["errors"], Is.Null, result.ToString());
        return result["data"].First.First;
    }

    [Test]
    public Task FinishedBookSearchUsesLiteralTitleKeysAndKeepsReadersWithNoCompletions() =>
        WithServicesAsync(async (services, db) =>
        {
            var reader = new AppUser("Reread", "reread@example.com");
            var other = new AppUser("Other", "other@example.com");
            var literal = new Book(@"Мир%_\том", "", [], []);
            var similar = new Book("Мир иной том", "", [], []);
            db.Users.AddRange(reader, other);
            db.Books.AddRange(literal, similar);
            db.ActiveBooks.AddRange(new ActiveBook(literal.Id, reader.Id) { ReadingNumber = 2 },
                new ActiveBook(similar.Id, other.Id) { ReadingFraction = 1 });
            await db.SaveChangesAsync();

            using var sql = new SqlCapture(db.Database.GetDbConnection().Database);
            foreach (var filter in new[] { "completedBook", "search" })
            {
                var result = await Query(services, $$"""
                    { users({{filter}}: "мир%_\\том", sort: COMPLETED) { totalCount items { id } } }
                    """);
                Assert.That((int)result["totalCount"], Is.EqualTo(1));
                Assert.That((Guid)result["items"][0]["id"], Is.EqualTo(reader.Id));
            }

            var last = await Query(services, "{ users(sort: COMPLETED, skip: 2, take: 1) { items { id } } }");
            Assert.That((Guid)last["items"][0]["id"], Is.EqualTo(_currentUser.Id));
            Assert.That(sql.Commands, Has.Some.Contains("\"TitleKey\""));
            Assert.That(sql.Commands, Has.Some.Contains("LEFT JOIN").And.Contains("GROUP BY"));
        });

    [Test]
    public async Task SearchUnitesNameAndFinishedBookBeforeSortingAndPaging()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var alice = new AppUser("Alice", "alice@example.com");
            var bob = new AppUser("Bob", "bob@example.com");
            var carol = new AppUser("Carol", "carol@example.com");
            db.Users.AddRange(alice, bob, carol);
            db.Entry(bob).Property(u => u.RegisteredAt).CurrentValue = null;
            db.Entry(alice).Property(u => u.RegisteredAt).CurrentValue = DateTime.UnixEpoch;
            var book = new Book("Alice in Wonderland", "Story", [], []);
            db.Books.Add(book);
            db.ActiveBooks.AddRange(new ActiveBook(book.Id, bob.Id) { ReadingNumber = 2 },
                new ActiveBook(book.Id, carol.Id) { ReadingFraction = .5 });
            db.BookOpinions.Add(new BookOpinion(5, "Great", carol.Id, book.Id));
            db.Subscriptions.AddRange(new Subscription(carol.Id, alice.Id) { TimeOfCreation = DateTime.UnixEpoch },
                new Subscription(bob.Id, alice.Id) { TimeOfCreation = DateTime.UnixEpoch },
                new Subscription(alice.Id, bob.Id));
            await db.SaveChangesAsync();

            async Task<string> First(string args, int count)
            {
                var row = await Query(services, $$"""
                    { users({{args}}, take: 1) { totalCount items { userName } } }
                    """);
                Assert.That((int)row["totalCount"], Is.EqualTo(count));
                return (string)row["items"][0]["userName"];
            }

            var page = await Query(services, """
                query ($skip: Int = 1, $take: Int = 1, $filter: AppUserFilterInput, $search: String = "Alice",
                       $sort: ReaderSort = POPULAR) {
                    users(skip: $skip, take: $take, where: $filter, search: $search, sort: $sort) {
                        items { userName }
                    }
                }
                """);
            Assert.That((string)page["items"][0]["userName"], Is.EqualTo("Bob"));
            Assert.That(await First("sort: POPULAR, search: \"aLiCe\"", 2), Is.EqualTo("Alice"));
            Assert.That(await First("sort: TRENDING, search: \"Alice\"", 2), Is.EqualTo("Bob"));
            Assert.That(await First("sort: COMPLETED", 4), Is.EqualTo("Bob"));
            Assert.That(await First("sort: REVIEWS", 4), Is.EqualTo("Carol"));
            Assert.That(await First("sort: NEWEST, search: \"@alice\"", 1), Is.EqualTo("Alice"));
            Assert.That(await First("sort: NEWEST, search: \"alice\"", 2), Is.EqualTo("Alice"));
            var excludeMe = $"where: {{ id: {{ neq: \"{_currentUser.Id}\" }} }}";
            Assert.That(await First("sort: NEWEST, " + excludeMe, 3), Is.EqualTo("Carol"));
        });
    }

    [Test]
    public async Task RecommendationsUsePublicRatingsSeparateNewBooksAndExcludeFollowedReaders()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var me = _currentUser.Id;
            var followed = new AppUser("friend", "f@example.com");
            var other = new AppUser("reader", "r@example.com");
            db.Users.AddRange(followed, other);
            db.Subscriptions.AddRange(new Subscription(me, followed.Id), new Subscription(followed.Id, other.Id));
            var common = Enumerable.Range(1, 3).Select(i => new Book($"Common {i}", "Story", [], [])).ToArray();
            var author = await DbDataCreator.CreateAuthorAsync(db);
            var next = new Book("Next", "Story", [], [new BookAuthor(author)]);
            var current = new Book("Current", "Story", [], []);
            db.Books.AddRange(common);
            db.Books.AddRange(next, current);
            foreach (var book in common)
            {
                foreach (var id in new[] { me, followed.Id, other.Id })
                {
                    db.ActiveBooks.Add(new ActiveBook(book.Id, id) { ReadingFraction = 1 });
                    db.BookOpinions.Add(new BookOpinion(id == me ? 5 : 4.5f, "Great", id, book.Id));
                }
            }

            db.ActiveBooks.AddRange(new ActiveBook(current.Id, me) { ReadingFraction = .4 },
                new ActiveBook(current.Id, other.Id) { ReadingFraction = .53 },
                new ActiveBook(current.Id, followed.Id) { ReadingFraction = .2 });
            db.BookOpinions.Add(new BookOpinion(5, "Great", other.Id, next.Id));
            await db.SaveChangesAsync();

            var fallback = await Query(services, $$"""
                { users(onlyUnfollowed: true, where: { id: { nin: ["{{other.Id}}"] } }, take: 1, sort: POPULAR) {
                    totalCount items { id }
                } }
                """);
            Assert.That((int)fallback["totalCount"], Is.Zero);

            var sections = await Query(services, Picks);
            Assert.That(JToken.DeepEquals(sections, await Query(services, Picks)), Is.True);
            var cards = sections.ToDictionary(s => (string)s["kind"], s => s["items"].Single());
            Assert.That(cards.Values.All(c => (string)c["reader"]["userName"] == "reader"), Is.True);
            var match = cards["SIMILAR"];
            Assert.That((int)match["match"], Is.InRange(1, 100));
            Assert.That((int)match["commonCount"], Is.EqualTo(3));
            Assert.That((int)match["similarRatings"], Is.EqualTo(3));
            Assert.That((double)match["books"][0]["grade"], Is.EqualTo(4.5));
            Assert.That((int)match["books"][0]["myGrade"], Is.EqualTo(5));
            var discovery = cards["DISCOVER"]["books"].Single()["book"];
            Assert.That((string)discovery["title"], Is.EqualTo("Next"));
            Assert.That((string)discovery["coverUrl"], Does.StartWith($"/api/books/{next.Id}/cover?v="));
            Assert.That((string)discovery["bookAuthors"].Single()["author"]["surname"], Is.EqualTo(author.Surname));
            Assert.That((int)cards["CIRCLE"]["mutualCount"], Is.EqualTo(1));
            Assert.That((int)cards["TOGETHER"]["progress"], Is.EqualTo(53));
            Assert.That((int)cards["TOGETHER"]["myProgress"], Is.EqualTo(40));
        });
    }

    [Test]
    public async Task MatchingBookDnaFindsReadersWithoutSharedBooksAndSkipsPlannedTitles()
    {
        await WithServicesAsync(async (services, db) =>
        {
            Assert.That(await Query(services, Picks), Is.Empty);
            var other = new AppUser("reader", "reader@example.com");
            db.Users.Add(other);
            var myBook = new Book("Mine", "Story", [], []);
            var planned = new Book("Planned", "Story", [], []);
            db.Books.AddRange(myBook, planned);
            db.LibraryPlans.Add(new LibraryPlan { BookId = planned.Id, UserId = _currentUser.Id });
            db.BookOpinions.AddRange(new BookOpinion(5, "Great", _currentUser.Id, myBook.Id),
                new BookOpinion(5, "Great", other.Id, planned.Id));
            foreach (var book in new[] { myBook, planned })
            {
                var analysis = new BookAnalysis { BookId = book.Id };
                var atmosphere = new DnaTrait("atmosphere", 5, "Evocative");
                analysis.Complete(DateTime.UtcNow, book == myBook
                    ? [new DnaTrait("characters", 5, "Vivid"), atmosphere]
                    : [atmosphere]);
                db.BookAnalyses.Add(analysis);
            }

            await db.SaveChangesAsync();
            var section = (await Query(services, Picks)).Single();
            Assert.That((string)section["kind"], Is.EqualTo("SIMILAR"));
            var card = section["items"].Single();
            Assert.That((string)card["reader"]["userName"], Is.EqualTo("reader"));
            Assert.That((int)card["commonCount"], Is.Zero);
            Assert.That(card["match"].Type, Is.EqualTo(JTokenType.Null));
        });
    }

    [Test]
    public async Task MultipleSharedBooksCannotCrowdAnotherReaderOutOfThePool()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var many = new AppUser("many", "many@example.com");
            var one = new AppUser("one", "one@example.com");
            db.Users.AddRange(many, one);
            for (int i = 0; i < 36; i++)
            {
                var book = new Book($"Book {i}", "Story", [], []);
                db.Books.Add(book);
                db.ActiveBooks.AddRange(new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = .5 },
                    new ActiveBook(book.Id, many.Id) { ReadingFraction = .5 });
                if (i == 0)
                {
                    db.ActiveBooks.Add(new ActiveBook(book.Id, one.Id) { ReadingFraction = .7 });
                }
            }

            await db.SaveChangesAsync();
            var together = (await Query(services, Picks)).Single();
            Assert.That((string)together["kind"], Is.EqualTo("TOGETHER"));
            var items = together["items"];
            Assert.That(items.Count(), Is.LessThanOrEqualTo(36));
            Assert.That(items.Select(i => (string)i["reader"]["userName"]), Does.Contain("one"));
        });
    }

    [Test]
    public async Task DailyPoolIsBoundedDistinctAndSkipsAdministrators()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var users = services.GetRequiredService<UserManager<AppUser>>();
            var roles = services.GetRequiredService<RoleManager<AppRole>>();
            var admin = new AppUser("admin", "admin@example.com");
            Assert.That((await users.CreateAsync(admin)).Succeeded, Is.True);
            Assert.That((await roles.CreateAsync(new AppRole { Name = RoleNamesConstants.Admin })).Succeeded, Is.True);
            Assert.That((await users.AddToRoleAsync(admin, RoleNamesConstants.Admin)).Succeeded, Is.True);
            var category = new Category("Travel");
            var me = await db.Users.FindAsync(_currentUser.Id);
            me.FavoriteCategories.Add(category);
            admin.FavoriteCategories.Add(category);
            var book = new Book("Trip", "Story", [], []);
            db.Books.Add(book);
            db.ActiveBooks.AddRange(new ActiveBook(book.Id, admin.Id), new ActiveBook(book.Id, me.Id));
            for (int i = 0; i < 46; i++)
            {
                var other = new AppUser($"reader{i}", $"r{i}@example.com");
                other.FavoriteCategories.Add(category);
                db.Users.Add(other);
            }

            await db.SaveChangesAsync();
            var sections = await Query(services, Picks);
            var names = sections.Single()["items"].Select(i => (string)i["reader"]["userName"]).ToArray();
            Assert.That(names, Has.Length.EqualTo(36));
            Assert.That(names, Is.Unique);
            Assert.That(names, Has.All.StartsWith("reader"));
            Assert.That(JToken.DeepEquals(sections, await Query(services, Picks)), Is.True);
        });
    }

    [Test]
    public async Task FavoriteCategoriesWorkWithoutInventingPercentagesAndGuestsGetNoPicks()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var me = await db.Users.FindAsync(_currentUser.Id);
            var other = new AppUser("reader", "r@example.com");
            var category = new Category("Fiction");
            me.FavoriteCategories.Add(category);
            other.FavoriteCategories.Add(category);
            db.Users.Add(other);
            await db.SaveChangesAsync();
            var card = (await Query(services, Picks)).Single()["items"].Single();
            Assert.That((string)card["sharedCategory"], Is.EqualTo("Fiction"));
            Assert.That((string)card["reader"]["favoriteCategories"].Single()["title"], Is.EqualTo("Fiction"));
            Assert.That(card["match"].Type, Is.EqualTo(JTokenType.Null));
        });

        _currentUser = null;
        await WithServicesAsync(async (services, _) => Assert.That(await Query(services, Picks), Is.Empty));
    }
}
