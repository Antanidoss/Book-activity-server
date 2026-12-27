using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;

namespace BookActivity.Domain.Test;

public class LibraryPicksTests : BaseTest
{
    [Test]
    public Task SharedRankingsAreReusedAcrossReadersAndRefreshAfterCommit() =>
        WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db, "Shared");
            var current = _currentUser;
            _currentUser = null;
            await Query(services);
            _currentUser = current;
            using (var sql = new SqlCapture(db.Database.GetDbConnection().Database))
            {
                var sections = await Query(services);
                Assert.That(sections.Select(s => (string)s["kind"]), Does.Not.Contain("POPULAR"));
                Assert.That(sql.Commands.Any(s => s.Contains("count(DISTINCT")), Is.False);
            }

            await using var tx = await db.Database.BeginTransactionAsync();
            db.ActiveBooks.Add(new ActiveBook(book.Id, current.Id));
            await db.SaveChangesAsync();
            Assert.That((await Query(services)).Select(s => (string)s["kind"]), Does.Not.Contain("POPULAR"));
            await tx.CommitAsync();
            var updated = await Query(services);
            Assert.That((string)updated[0]["kind"], Is.EqualTo("POPULAR"));
            Assert.That((bool)updated[0]["items"][0]["isActiveBook"], Is.True);
        });

    private static async Task<JArray> Query(IServiceProvider services)
    {
        var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
        const string query = """
            { libraryPicks { kind items {
                id title imageDataBase64 openLibraryCoverId averageRating bookOpinionsCount isActiveBook
                bookAuthors { author { firstName surname } }
            } } }
            """;
        var result = JObject.Parse((await executor.ExecuteAsync(query)).ToJson());
        Assert.That(result["errors"], Is.Null, result.ToString());
        return (JArray)result["data"]["libraryPicks"];
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ColdStartUsesDistinctReadersRatingsAndDailyPicksWithoutDuplicates(bool guest)
    {
        await WithServicesAsync(async (services, db) =>
        {
            var reader = _currentUser.Id;
            if (guest)
            {
                _currentUser = null;
            }

            Assert.That(await Query(services), Is.Empty);
            var other = new AppUser("other", "other@example.com");
            db.Users.Add(other);
            var books = Enumerable.Range(1, 30).Select(i => new Book($"Book {i}", "Description", [], [])
            {
                TimeOfCreation = DateTime.UnixEpoch.AddDays(i)
            }).ToArray();
            db.Books.AddRange(books);
            db.ActiveBooks.AddRange(new ActiveBook(books[0].Id, reader), new ActiveBook(books[0].Id, other.Id),
                new ActiveBook(books[1].Id, other.Id), new ActiveBook(books[1].Id, other.Id));
            db.BookOpinions.AddRange(new BookOpinion(5, "Great", other.Id, books[0].Id),
                new BookOpinion(4.5f, "Good", other.Id, books[2].Id), new BookOpinion(3, "Ok", other.Id, books[3].Id));
            await db.SaveChangesAsync();

            var rows = await Query(services);
            Assert.That(rows.Select(r => (string)r["kind"]),
                Is.EqualTo(new[] { "POPULAR", "RATED", "RECENT", "DAILY" }));
            Assert.That((string)rows[0]["items"][0]["title"], Is.EqualTo("Book 1"));
            Assert.That((bool)rows[0]["items"][0]["isActiveBook"], Is.EqualTo(!guest));
            Assert.That(rows[1]["items"].Select(b => (string)b["title"]), Is.EqualTo(new[] { "Book 3" }));
            Assert.That((string)rows[2]["items"][0]["title"], Is.EqualTo("Book 30"));
            Assert.That(rows.SelectMany(r => r["items"]).Select(b => (string)b["id"]), Is.Unique);
            Assert.That(rows.All(r => r["items"].Count() is > 0 and <= 8), Is.True);
            Assert.That(JToken.DeepEquals(rows, await Query(services)), Is.True);
        });
    }

    [Test]
    public async Task SmallCatalogWithoutActivityHasTwoRowsAndNoEmptyRecommendations()
    {
        await WithServicesAsync(async (services, db) =>
        {
            db.Books.AddRange(Enumerable.Range(1, 6).Select(i => new Book($"Book {i}", "Description", [], [])));
            await db.SaveChangesAsync();

            var rows = await Query(services);
            Assert.That(rows.Select(r => (string)r["kind"]), Is.EqualTo(new[] { "RECENT", "DAILY" }));
            Assert.That(rows.SelectMany(r => r["items"]).Select(b => (string)b["id"]).Distinct().Count(),
                Is.EqualTo(6));
        });
    }

    [Test]
    public async Task FinishedBooksSuggestTheSameAuthorUnlessTheReaderRatedThemLow()
    {
        await WithServicesAsync(async (services, db) =>
        {
            foreach (var name in new[] { "Finished", "Disliked", "Started" })
            {
                var author = await DbDataCreator.CreateAuthorAsync(db, "Author", name);
                var source = new Book(name, "Description", [], [new BookAuthor(author)]);
                db.Books.AddRange(source, new Book($"{name} sequel", "Description", [], [new BookAuthor(author)]));
                db.ActiveBooks.Add(new ActiveBook(source.Id, _currentUser.Id)
                {
                    ReadingFraction = name == "Started" ? 0.5 : 1
                });
                if (name == "Disliked")
                {
                    db.BookOpinions.Add(new BookOpinion(2, "Not for me", _currentUser.Id, source.Id));
                }
            }

            await db.SaveChangesAsync();
            var rows = await Query(services);
            Assert.That((string)rows[0]["kind"], Is.EqualTo("PERSONAL"));
            Assert.That(rows[0]["items"].Select(b => (string)b["title"]), Is.EqualTo(new[] { "Finished sequel" }));
        });
    }

    [Test]
    public async Task PersonalPicksUseOnlyViewerPreferencesAndExcludeOwnedAndRatedBooks()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var user = await db.Users.FindAsync(_currentUser.Id);
            var favorite = await DbDataCreator.CreateCategoryAsync(db);
            var author = await DbDataCreator.CreateAuthorAsync(db);
            var other = new AppUser("other", "other@example.com");
            other.FavoriteCategories.Add(new Category("Other"));
            db.Users.Add(other);
            user.FavoriteCategories.Add(favorite);
            var liked = new Book("Liked", "Description", [], [new BookAuthor(author)]);
            var owned = new Book("Owned", "Description", [], [], new BookCategory(favorite));
            db.Books.AddRange(liked, owned, new Book("Same author", "Description", [], [new BookAuthor(author)]),
                new Book("Favorite category", "Description", [], [], new BookCategory(favorite)),
                new Book("Unrelated", "Description", [], [], new BookCategory(other.FavoriteCategories.Single())));
            db.ActiveBooks.Add(new ActiveBook(owned.Id, user.Id));
            db.BookOpinions.Add(new BookOpinion(4, "Good", user.Id, liked.Id));
            await db.SaveChangesAsync();

            var rows = await Query(services);
            Assert.That((string)rows[0]["kind"], Is.EqualTo("PERSONAL"));
            var items = rows[0]["items"];
            Assert.That(items.Select(b => (string)b["title"]),
                Is.EquivalentTo(new[] { "Same author", "Favorite category" }));
            var match = items.Single(b => (string)b["title"] == "Same author");
            Assert.That((string)match["bookAuthors"][0]["author"]["surname"], Is.EqualTo(author.Surname));
        });
    }
}
