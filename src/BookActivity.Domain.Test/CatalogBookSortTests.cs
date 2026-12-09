using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;

namespace BookActivity.Domain.Test;

public class CatalogBookSortTests : BaseTest
{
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
