using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;

namespace BookActivity.Domain.Test;

public class BookOpinionQueryTests : BaseTest
{
    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async Task BookReviewsCanBeLoaded(bool hasReview, bool hasAvatar)
    {
        await WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            if (hasReview)
            {
                if (hasAvatar) db.Users.Single(u => u.Id == _currentUser.Id).AvatarImage = new byte[] { 1, 2, 3 };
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
            if (hasReview) Assert.That(opinions.GetProperty("items")[0].GetProperty("user").GetProperty("avatarDataBase64").GetString(), Is.EqualTo(hasAvatar ? "AQID" : null));
        });
    }
    [Test]
    public async Task ReadersReturnTheirAvatar()
    {
        await WithServicesAsync(async (services, db) =>
        {
            db.Users.Single(u => u.Id == _currentUser.Id).AvatarImage = new byte[] { 1, 2, 3 };
            await db.SaveChangesAsync();
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            var response = await executor.ExecuteAsync("{ users(skip: 0, take: 20, order: { id: ASC }) { items { id userName avatarDataBase64 } } }");
            using var json = JsonDocument.Parse(response.ToJson());
            Assert.That(json.RootElement.TryGetProperty("errors", out _), Is.False, response.ToJson());
            Assert.That(json.RootElement.GetProperty("data").GetProperty("users").GetProperty("items")[0].GetProperty("avatarDataBase64").GetString(), Is.EqualTo("AQID"));
        });
    }
}
