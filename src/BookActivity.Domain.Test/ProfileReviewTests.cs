using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;

namespace BookActivity.Domain.Test;

public class ProfileReviewTests : BaseTest
{
    [Test]
    public async Task ProfilePagesOnlyThisReadersReviewsNewestFirst()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var other = new AppUser("Other", "other@example.com");
            db.Users.Add(other);
            var start = DateTime.UtcNow.AddDays(-6);
            for (var i = 1; i <= 5; i++)
            {
                var book = await DbDataCreator.CreateBookAsync(db, title: $"Book {i}",
                    authorIds: [], categoryIds: []);
                db.BookOpinions.Add(new BookOpinion(4.5f, $"Review {i}", _currentUser.Id, book.Id)
                {
                    TimeOfCreation = start.AddDays(i)
                });
                db.BookOpinions.Add(new BookOpinion(3, "Other review", other.Id, book.Id));
            }

            await db.SaveChangesAsync();
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            foreach (var skip in new[] { 0, 4 })
            {
                var result = await executor.ExecuteAsync($$"""
                    {
                      profileReviews(userId: "{{_currentUser.Id}}", skip: {{skip}}, take: 4) {
                        totalCount
                        items { id grade description bookId bookTitle bookImageDataBase64 bookOpenLibraryCoverId }
                      }
                    }
                    """);
                using var json = JsonDocument.Parse(result.ToJson());
                Assert.That(json.RootElement.TryGetProperty("errors", out _), Is.False, result.ToJson());
                var reviews = json.RootElement.GetProperty("data").GetProperty("profileReviews");
                Assert.That(reviews.GetProperty("totalCount").GetInt32(), Is.EqualTo(5));
                var items = reviews.GetProperty("items").EnumerateArray().ToArray();
                Assert.That(items.Select(i => i.GetProperty("bookTitle").GetString()),
                    Is.EqualTo(Enumerable.Range(1, 5).Reverse().Skip(skip).Take(4).Select(i => $"Book {i}")));
                Assert.That(items[0].GetProperty("grade").GetDouble(), Is.EqualTo(4.5));
            }
        });
    }
}
