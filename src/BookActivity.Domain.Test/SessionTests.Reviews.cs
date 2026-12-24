using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookActivity.Common.Test;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    [Test]
    public async Task RatingOnlyReviewCanBeRetriedWithoutCreatingADuplicate()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await DbDataCreator.CreateBookAsync(db);
            await Login(client);

            const string url = "/bookOpinion/add";
            using var empty = await client.PostAsJsonAsync(url, new
            {
                bookId = book.Id
            });
            Assert.That(empty.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            using var added = await client.PostAsJsonAsync(url, new
            {
                bookId = book.Id,
                grade = 4.5
            });
            Assert.That(added.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using var retry = await client.PostAsJsonAsync(url,
                new
                {
                    bookId = book.Id,
                    grade = 4.5,
                    description = " "
                });
            Assert.That(retry.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            var review = await db.BookOpinions.AsNoTracking().SingleAsync();
            Assert.That(review.Grade, Is.EqualTo(4.5));
            Assert.That(review.Description, Is.Empty);
        });
    }

    [Test]
    public async Task ProfileReviewChangesRequireOwnershipAndPreserveOtherReviews()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var other = new AppUser("Other", "other@example.com");
            db.Users.Add(other);
            var own = new BookOpinion(2, "First", _currentUser.Id, book.Id);
            var foreign = new BookOpinion(3, "Other", other.Id, book.Id);
            db.BookOpinions.AddRange(own, foreign);
            db.BookOpinionLikes.Add(new BookOpinionLike(book.Id, own.UserId, other.Id));
            db.BookOpinionDislikes.Add(new BookOpinionDislike(book.Id, own.UserId, own.UserId));
            await db.SaveChangesAsync();
            var url = $"/bookOpinion/{own.Id}";
            var edit = new
            {
                grade = 4.5,
                description = "Updated",
                userId = other.Id
            };
            using var anonymous = await client.DeleteAsync(url);
            Assert.That(anonymous.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            await Login(client);

            static async Task CheckError(HttpResponseMessage response, int code)
            {
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
                var error = await response.Content.ReadFromJsonAsync<JsonElement>();
                Assert.That(error.GetProperty("errorCode").GetInt32(), Is.EqualTo(code));
            }

            var otherUrl = $"/bookOpinion/{foreign.Id}";
            await CheckError(await client.PutAsJsonAsync(otherUrl, edit), 4029);
            await CheckError(await client.DeleteAsync(otherUrl), 4029);
            await CheckError(await client.PutAsJsonAsync(url, new
            {
                grade = 6,
                description = "Bad"
            }), 4028);
            await CheckError(await client.PutAsJsonAsync(url, new
            {
                description = "No grade"
            }), 4028);
            await CheckError(await client.PutAsJsonAsync(url, new
            {
                grade = 2,
                description = new string('x', 1001)
            }),
                4028);
            var original = await db.BookOpinions.AsNoTracking().SingleAsync(o => o.Id == own.Id);
            Assert.That(original.Description, Is.EqualTo("First"));

            using var edited = await client.PutAsJsonAsync(url, edit);
            Assert.That(edited.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var updated = await db.BookOpinions.AsNoTracking().SingleAsync(o => o.Id == own.Id);
            Assert.That(updated.Description, Is.EqualTo(edit.description));
            Assert.That(updated.Grade, Is.EqualTo(edit.grade));
            Assert.That(updated.TimeOfCreation, Is.EqualTo(original.TimeOfCreation));

            using var cleared = await client.PutAsJsonAsync(url, new
            {
                grade = 0
            });
            Assert.That(cleared.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var ratingOnly = await db.BookOpinions.AsNoTracking().SingleAsync(o => o.Id == own.Id);
            Assert.That(ratingOnly.Description, Is.Empty);
            Assert.That(ratingOnly.Grade, Is.Zero);
            Assert.That(await db.BookOpinionLikes.CountAsync(), Is.EqualTo(1));
            Assert.That(await db.BookOpinionDislikes.CountAsync(), Is.EqualTo(1));

            using var deleted = await client.DeleteAsync(url);
            Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await db.BookOpinionLikes.AnyAsync(), Is.False);
            Assert.That(await db.BookOpinionDislikes.AnyAsync(), Is.False);
            Assert.That((await db.BookOpinions.AsNoTracking().SingleAsync()).Description, Is.EqualTo("Other"));
            await CheckError(await client.PutAsJsonAsync(url, edit), 4029);

            using var replacement = await client.PostAsJsonAsync("/bookOpinion/add",
                new
                {
                    bookId = book.Id,
                    grade = 3,
                    description = "Replacement"
                });
            Assert.That(replacement.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var replacementId = await db.BookOpinions.AsNoTracking().Where(o => o.UserId == own.UserId)
                .Select(o => o.Id).SingleAsync();
            var target = $"bookId={book.Id}&userIdOpinion={own.UserId}&opinionId=";
            await CheckError(await client.PostAsync($"/bookOpinion/addLike?{target}{own.Id}", null), 4029);
            Assert.That(await db.BookOpinionLikes.AnyAsync(), Is.False);
            using var liked = await client.PostAsync($"/bookOpinion/addLike?{target}{replacementId}", null);
            Assert.That(liked.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            await CheckError(await client.DeleteAsync($"/bookOpinion/removeLike?{target}{own.Id}"), 4029);
            Assert.That(await db.BookOpinionLikes.AnyAsync(), Is.True);
        });
    }
}
