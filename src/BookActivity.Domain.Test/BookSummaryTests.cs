using HotChocolate;
using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using HotChocolate.Execution;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;

namespace BookActivity.Domain.Test;

public class BookSummaryTests : BaseTest
{
    [Test]
    public async Task BookSummariesIncludeRatingsAndUserSpecificState()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var author = await DbDataCreator.CreateAuthorAsync(db);
            var category = await DbDataCreator.CreateCategoryAsync(db);
            var first = await DbDataCreator.CreateBookAsync(db, title: "First", authorIds: new[] { author.Id }, categoryIds: new[] { category.Id });
            first.OpenLibraryCoverId = 123;
            var second = await DbDataCreator.CreateBookAsync(db, title: "Second", authorIds: new[] { author.Id }, categoryIds: new[] { category.Id });
            var other = new AppUser("other", "other@example.com");
            db.Users.Add(other);
            db.ActiveBooks.Add(new ActiveBook(first.Id, _currentUser.Id) { ReadingFraction = 10.0 / 100 });
            db.BookOpinions.Add(new BookOpinion(3, "one", _currentUser.Id, first.Id));
            db.BookOpinions.Add(new BookOpinion(5, "two", other.Id, first.Id));
            await db.SaveChangesAsync();
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            var response = await executor.ExecuteAsync($"{{ books(take: 10) {{ items {{ id openLibraryCoverId averageRating bookOpinionsCount isActiveBook hasOpinion hasOther: hasOpinion(userId: \"{other.Id}\") }} }} }}");
            using var json = JsonDocument.Parse(response.ToJson());
            Assert.That(json.RootElement.TryGetProperty("errors", out _), Is.False, response.ToJson());
            var books = json.RootElement.GetProperty("data").GetProperty("books").GetProperty("items").EnumerateArray().ToArray();
            var a = books.Single(b => b.GetProperty("id").GetGuid() == first.Id);
            var b = books.Single(b => b.GetProperty("id").GetGuid() == second.Id);
            Assert.Multiple(() =>
            {
                Assert.That(a.GetProperty("openLibraryCoverId").GetInt32(), Is.EqualTo(123));
                Assert.That(a.GetProperty("averageRating").GetSingle(), Is.EqualTo(4));
                Assert.That(a.GetProperty("bookOpinionsCount").GetInt32(), Is.EqualTo(2));
                Assert.That(a.GetProperty("isActiveBook").GetBoolean(), Is.True);
                Assert.That(a.GetProperty("hasOpinion").GetBoolean(), Is.True);
                Assert.That(a.GetProperty("hasOther").GetBoolean(), Is.True);
                Assert.That(b.GetProperty("averageRating").GetSingle(), Is.Zero);
                Assert.That(b.GetProperty("isActiveBook").GetBoolean(), Is.False);
                Assert.That(b.GetProperty("hasOther").GetBoolean(), Is.False);
            });
        });
    }
}
