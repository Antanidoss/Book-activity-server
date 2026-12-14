using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using BookActivity.Shared.Constants;
using Microsoft.AspNetCore.Identity;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;

namespace BookActivity.Domain.Test;

public class BookOpinionQueryTests : BaseTest
{
    [Test, Category("ReaderCatalogSearchAudit")]
    public async Task ReadersCanBeFoundByTheFullNameShownOnTheirProfile()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var reader = db.Users.Single(u => u.Id == _currentUser.Id);
            reader.FirstName = "Alice";
            reader.LastName = "Lind";
            await db.SaveChangesAsync();
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();

            foreach (var search in new[] { "Alice", "Lind", "Alice Lind", " ALICE lind " })
            {
                var result = await executor.ExecuteAsync($"{{ users(name: \"{search}\") {{ items {{ id }} }} }}");
                using var json = JsonDocument.Parse(result.ToJson());
                Assert.That(json.RootElement.TryGetProperty("errors", out _), Is.False, result.ToJson());
                var ids = json.RootElement.GetProperty("data").GetProperty("users").GetProperty("items")
                    .EnumerateArray().Select(item => item.GetProperty("id").GetGuid());
                Assert.That(ids, Does.Contain(reader.Id), search);
            }
        });
    }

    [Test]
    public async Task ReadersCanBeFilteredByNameAndCompletedBookBeforePaging()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var user = db.Users.Single(u => u.Id == _currentUser.Id);
            user.UserName = "Alice Reader";
            var finished = await DbDataCreator.CreateBookAsync(db, title: "Dune", authorIds: Array.Empty<Guid>(), categoryIds: Array.Empty<Guid>());
            var unfinished = await DbDataCreator.CreateBookAsync(db, title: "Foundation", authorIds: Array.Empty<Guid>(), categoryIds: Array.Empty<Guid>());
            var epub = await DbDataCreator.CreateBookAsync(db, title: "EPUB", authorIds: Array.Empty<Guid>(), categoryIds: Array.Empty<Guid>());
            db.ActiveBooks.Add(new ActiveBook(finished.Id, user.Id) { ReadingFraction = 100.0 / 100 });
            db.ActiveBooks.Add(new ActiveBook(unfinished.Id, user.Id) { ReadingFraction = 50.0 / 100 });
            db.ActiveBooks.Add(new ActiveBook(epub.Id, user.Id) { ReadingFraction = 1 });
            await db.SaveChangesAsync();
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            foreach (var (name, book, expected) in new[] { ("alice", "dune", 1), ("alice", "epub", 1), ("alice", "foundation", 0), ("other", "dune", 0), ("", "", 1) })
            {
                var response = await executor.ExecuteAsync($"{{ users(name: \"{name}\", completedBook: \"{book}\", skip: 0, take: 1) {{ totalCount items {{ id activeBookCount completedBookCount }} }} }}");
                using var json = JsonDocument.Parse(response.ToJson());
                Assert.That(json.RootElement.TryGetProperty("errors", out _), Is.False, response.ToJson());
                Assert.That(json.RootElement.GetProperty("data").GetProperty("users").GetProperty("totalCount").GetInt32(), Is.EqualTo(expected));
                if (expected == 1)
                {
                    var reader = json.RootElement.GetProperty("data").GetProperty("users").GetProperty("items")[0];
                    Assert.That(reader.GetProperty("activeBookCount").GetInt32(), Is.EqualTo(3));
                    Assert.That(reader.GetProperty("completedBookCount").GetInt32(), Is.EqualTo(2));
                }
            }
        });
    }
    [Test]
    public async Task ReadersExcludeAdminsBeforeFilteringAndPaging()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var users = services.GetRequiredService<UserManager<AppUser>>();
            var roles = services.GetRequiredService<RoleManager<AppRole>>();
            var admin = new AppUser("AdminReader", "admin@example.com");
            Assert.That((await users.CreateAsync(admin)).Succeeded, Is.True);
            Assert.That((await roles.CreateAsync(new AppRole { Name = RoleNamesConstants.Admin })).Succeeded, Is.True);
            Assert.That((await users.AddToRoleAsync(admin, RoleNamesConstants.Admin)).Succeeded, Is.True);
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            foreach (var (name, expected) in new[] { ("", 1), ("Admin", 0) })
            {
                var response = await executor.ExecuteAsync($"{{ users(name: \"{name}\", skip: 0, take: 1) {{ totalCount items {{ id }} }} }}");
                using var json = JsonDocument.Parse(response.ToJson());
                Assert.That(json.RootElement.TryGetProperty("errors", out _), Is.False, response.ToJson());
                var result = json.RootElement.GetProperty("data").GetProperty("users");
                Assert.That(result.GetProperty("totalCount").GetInt32(), Is.EqualTo(expected));
                Assert.That(result.GetProperty("items").GetArrayLength(), Is.EqualTo(expected));
                if (expected == 1)
                    Assert.That(result.GetProperty("items")[0].GetProperty("id").GetGuid(), Is.EqualTo(_currentUser.Id));
            }
        });
    }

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
                if (hasAvatar)
                    db.Users.Single(u => u.Id == _currentUser.Id).AvatarImage = new byte[] { 1, 2, 3 };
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
            if (hasReview)
                Assert.That(opinions.GetProperty("items")[0].GetProperty("user").GetProperty("avatarDataBase64").GetString(), Is.EqualTo(hasAvatar ? "AQID" : null));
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
