using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookActivity.Common.Test;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Shared.Constants;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    private async Task LoginCatalogAdminAsync(HttpClient client, IServiceProvider services)
    {
        var roles = services.GetRequiredService<RoleManager<AppRole>>();
        var users = services.GetRequiredService<UserManager<AppUser>>();
        var user = await users.FindByIdAsync(_currentUser.Id.ToString());
        Assert.That((await roles.CreateAsync(new AppRole { Name = RoleNamesConstants.Admin })).Succeeded, Is.True);
        Assert.That((await users.AddToRoleAsync(user, RoleNamesConstants.Admin)).Succeeded, Is.True);
        await Login(client);
    }

    [Test, Category("BackendLogicAudit")]
    public async Task RenamingBookToExistingTitleReturnsClientError()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            await LoginCatalogAdminAsync(client, scope.ServiceProvider);
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var first = await DbDataCreator.CreateBookAsync(db, "First", authorIds: [], categoryIds: []);
            var second = await DbDataCreator.CreateBookAsync(db, "Second", authorIds: [], categoryIds: []);

            using var response = await client.PutAsJsonAsync("/book/update", new
            {
                bookId = second.Id,
                title = first.Title
            });

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var error = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(error.GetProperty("errorCode").GetInt32(), Is.EqualTo(4025));
            Assert.That(await db.Books.Where(b => b.Id == second.Id).Select(b => b.Title).SingleAsync(),
                Is.EqualTo("Second"));
        });
    }

    [Test, Category("BackendLogicAudit")]
    public async Task DeletingBookRemovesReviewAndItsReactions()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            await LoginCatalogAdminAsync(client, scope.ServiceProvider);
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var reviewer = new AppUser("Reviewer", "reviewer@example.com");
            db.Users.Add(reviewer);
            db.BookOpinions.Add(new BookOpinion(4, "Worth reading", reviewer.Id, book.Id));
            db.BookOpinionLikes.Add(new BookOpinionLike(book.Id, reviewer.Id, _currentUser.Id));
            db.BookOpinionDislikes.Add(new BookOpinionDislike(book.Id, reviewer.Id, reviewer.Id));
            await db.SaveChangesAsync();

            using var response = await client.DeleteAsync($"/book/remove?bookId={book.Id}");

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await db.Books.AnyAsync(b => b.Id == book.Id), Is.False);
            Assert.That(await db.BookOpinions.AnyAsync(o => o.BookId == book.Id), Is.False);
            Assert.That(await db.BookOpinionLikes.AnyAsync(l => l.BookId == book.Id), Is.False);
            Assert.That(await db.BookOpinionDislikes.AnyAsync(l => l.BookId == book.Id), Is.False);
        });
    }
}
