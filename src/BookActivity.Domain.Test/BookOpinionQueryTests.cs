using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;

namespace BookActivity.Domain.Test;

public class BookOpinionQueryTests : BaseTest
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task BookReviewsCanBeLoaded(bool hasReview)
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            if (hasReview)
            {
                db.BookOpinions.Add(new BookOpinion(4, "review", _currentUser.Id, book.Id));
                await db.SaveChangesAsync();
            }
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            var response = await executor.ExecuteAsync($"{{ bookOpinions(where: {{ bookId: {{ eq: \"{book.Id}\" }} }}, skip: 0, take: 8, order: {{ userId: ASC }}) {{ totalCount items {{ user {{ id userName avatarDataBase64 }} description hasLike hasDislike bookId grade likesCount dislikesCount }} }} }}");
            using var json = JsonDocument.Parse(response.ToJson());
            Assert.That(json.RootElement.TryGetProperty("errors", out _), Is.False, response.ToJson());
            var opinions = json.RootElement.GetProperty("data").GetProperty("bookOpinions");
            Assert.That(opinions.GetProperty("totalCount").GetInt32(), Is.EqualTo(hasReview ? 1 : 0));
            Assert.That(opinions.GetProperty("items").GetArrayLength(), Is.EqualTo(hasReview ? 1 : 0));
        });
    }
}
