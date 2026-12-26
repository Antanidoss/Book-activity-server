using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;

namespace BookActivity.Domain.Test;

public class CatalogBookSortTests : BaseTest
{
    [Test]
    public Task SearchUsesTheSameCaseMappingAsStoredKeys() =>
        WithServicesAsync(async (services, db) =>
        {
            db.Books.Add(new Book("Цвет Kırmızı", "", [], []));
            await db.SaveChangesAsync();
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            const string query = """{ books(search: "kırmızı") { totalCount } }""";
            var result = JObject.Parse((await executor.ExecuteAsync(query)).ToJson());
            Assert.That(result["errors"], Is.Null, result.ToString());
            Assert.That((int)result["data"]["books"]["totalCount"], Is.EqualTo(1));
        });

    [Test]
    public Task CombinedSearchRanksEachBookOnceAndAggregatesBeforePaging() =>
        WithServicesAsync(async (services, db) =>
        {
            var author = new Author("Лев", "Мир%_");
            var match = new Book("Мир%_ один", "", [], [new BookAuthor(author)]);
            var unread = new Book("Мир%_ два", "", [], []);
            var other = new Book("Мирный", "", [], []);
            var reader = new AppUser("reader", "reader@example.com");
            db.Users.Add(reader);
            db.Books.AddRange(match, unread, other);
            db.BookOpinions.AddRange(new BookOpinion(3, "", reader.Id, match.Id),
                new BookOpinion(5, "", _currentUser.Id, match.Id),
                new BookOpinion(4, "", _currentUser.Id, other.Id));
            await db.SaveChangesAsync();

            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            using var sql = new SqlCapture(db.Database.GetDbConnection().Database);
            const string query = """
                { books(search: "МИР%_", sort: POPULAR, ratingRange: { from: 4, to: 4 }, take: 1) {
                    totalCount items { title }
                } }
                """;
            var result = JObject.Parse((await executor.ExecuteAsync(query)).ToJson());
            Assert.That(result["errors"], Is.Null, result.ToString());
            Assert.That((int)result["data"]["books"]["totalCount"], Is.EqualTo(1));
            Assert.That((string)result["data"]["books"]["items"].Single()["title"], Is.EqualTo(match.Title));
            var page = sql.Commands.Single(s => s.Contains("active_books") && s.Contains("LIMIT"));
            Assert.That(page, Does.Contain("GROUP BY").And.Contain("HAVING").And.Contain("LEFT JOIN"));
            Assert.That(page, Does.Contain("WHERE").And.Contain("ANY ("));
        });

    [Test]
    public Task BroadFilteredSearchKeepsMatchesBeyondTheFirstPage() =>
        WithServicesAsync(async (services, db) =>
        {
            var books = Enumerable.Range(0, 300).Select(i => new Book($"Series {i}", "", [], [])
            {
                TimeOfCreation = DateTime.UnixEpoch.AddDays(i)
            }).ToArray();
            db.Books.AddRange(books);
            db.Books.Add(new Book("Author match", "", [], [new BookAuthor(new Author("Series", "Smith"))]));
            db.BookOpinions.AddRange(books.Select(b => new BookOpinion(4, "", _currentUser.Id, b.Id)));
            db.ActiveBooks.Add(new ActiveBook(books[0].Id, _currentUser.Id));
            await db.SaveChangesAsync();

            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            const string query = """
                { books(search: "Series", sort: POPULAR, averageRatingFrom: 4, skip: 299, take: 1) {
                    totalCount items { title }
                }
                  all: books(search: "Series", sort: NEWEST, take: 1) { totalCount items { title } }
                }
                """;
            var result = JObject.Parse((await executor.ExecuteAsync(query)).ToJson());
            Assert.That(result["errors"], Is.Null, result.ToString());
            Assert.That((int)result["data"]["books"]["totalCount"], Is.EqualTo(300));
            Assert.That((string)result["data"]["books"]["items"][0]["title"], Is.EqualTo("Series 1"));
            Assert.That((int)result["data"]["all"]["totalCount"], Is.EqualTo(301));
            Assert.That((string)result["data"]["all"]["items"][0]["title"], Is.EqualTo("Author match"));
        });

    [Test]
    public async Task FractionalRatingRangeFiltersBeforeCountingAndPaging()
    {
        await WithServicesAsync(async (services, db) =>
        {
            foreach (var rating in new[] { 4f, 4.5f, 5f })
            {
                var book = new Book($"Rating {rating}", "Description", [], []);
                db.Books.Add(book);
                db.BookOpinions.Add(new BookOpinion(rating, "Review", _currentUser.Id, book.Id));
            }

            await db.SaveChangesAsync();
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            const string query = """
                query ($ratingRange: CatalogRatingRangeInput = { from: 4.5, to: 5 }) {
                    books(ratingRange: $ratingRange, take: 1) { totalCount items { title } }
                }
                """;
            var result = JObject.Parse((await executor.ExecuteAsync(query)).ToJson());
            Assert.That(result["errors"], Is.Null, result.ToString());
            Assert.That((int)result["data"]["books"]["totalCount"], Is.EqualTo(2));
            Assert.That(result["data"]["books"]["items"].Count(), Is.EqualTo(1));
        });
    }

    [TestCase("-0.5", "4")]
    [TestCase("0", "5.5")]
    [TestCase("4.5", "4")]
    public async Task InvalidRatingRangeIsRejected(string from, string to)
    {
        await WithServicesAsync(async (services, _) =>
        {
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            var query = $$"""
                { books(ratingRange: { from: {{from}}, to: {{to}} }) { totalCount } }
                """;
            var result = JObject.Parse((await executor.ExecuteAsync(query)).ToJson());
            Assert.That((int)result["errors"][0]["extensions"]["errorCode"], Is.EqualTo(4030));
        });
    }

    [Test]
    public async Task CatalogSortsFilteredBooksBeforePaging()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var other = new AppUser("other", "other@example.com");
            db.Users.Add(other);
            var titles = new[] { "Unread", "Many readers", "One reader", "New unread", "Outside filter" };
            var books = titles.Select((title, i) => new Book(title, title, [], [])
            {
                TimeOfCreation = DateTime.UnixEpoch.AddDays(i)
            }).ToArray();
            db.Books.AddRange(books);
            db.ActiveBooks.AddRange(
                new ActiveBook(books[1].Id, _currentUser.Id) { ReadingFraction = 1 },
                new ActiveBook(books[1].Id, other.Id),
                new ActiveBook(books[2].Id, other.Id),
                new ActiveBook(books[2].Id, other.Id));
            foreach (var book in books.Take(4))
            {
                db.BookOpinions.Add(new BookOpinion(4, "Review", _currentUser.Id, book.Id));
            }

            await db.SaveChangesAsync();
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            foreach (var (sort, expected) in new[]
            {
                ("NEWEST", new[] { "New unread", "One reader", "Many readers", "Unread" }),
                ("OLDEST", new[] { "Unread", "Many readers", "One reader", "New unread" }),
                ("POPULAR", new[] { "Many readers", "One reader", "New unread", "Unread" })
            })
            {
                for (var skip = 0; skip < expected.Length; skip++)
                {
                    var query = $$"""
                        { books(sort: {{sort}}, averageRatingFrom: 4, averageRatingTo: 4, skip: {{skip}}, take: 1) {
                            totalCount items { title }
                        } }
                        """;
                    var result = JObject.Parse((await executor.ExecuteAsync(query)).ToJson());
                    Assert.That(result["errors"], Is.Null, result.ToString());
                    Assert.That((int)result["data"]["books"]["totalCount"], Is.EqualTo(expected.Length));
                    Assert.That((string)result["data"]["books"]["items"][0]["title"], Is.EqualTo(expected[skip]), sort);
                }
            }
        });
    }
}
