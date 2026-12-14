using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookActivity.Common.Test;
using BookActivity.Domain.Commands.BookRequests;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Shared.Constants;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    [Test]
    public async Task ReadersCanRequestTheSameBookAndEachReceivesOneResolution()
    {
        const string url = "/book-requests";
        const string isbn = "9780306406157";
        await WithApi(async (client, services) =>
        {
            var guest = await client.PostAsJsonAsync(url, new
            {
                isbn
            });
            Assert.That(guest.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            await Login(client);
            foreach (var details in new[] { new { title = " ", isbn = "" }, new { title = "", isbn = "123" } })
            {
                var invalid = await client.PostAsJsonAsync(url, details);
                Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
                var body = await invalid.Content.ReadFromJsonAsync<JsonElement>();
                Assert.That(body.GetProperty("errorCode").GetInt32(), Is.EqualTo((int)ApiErrorCode.InvalidBookRequest));
            }

            var submitted = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => client.PostAsJsonAsync(url,
                new
                {
                    isbn,
                    title = "  Requested book ",
                    author = "Requested author"
                })));
            Assert.That(submitted.Select(r => r.StatusCode), Is.All.EqualTo(HttpStatusCode.NoContent));
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            var path = $"{url}/{Guid.NewGuid()}";
            Assert.That((await client.PostAsync($"{path}/existing/{Guid.NewGuid()}", null)).StatusCode,
                Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That((await client.PostAsync($"{path}/create", null)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var sender = scope.ServiceProvider.GetRequiredService<ISender>();
            var other = new AppUser("OtherReader", "other@example.test");
            db.Users.Add(other);
            await db.SaveChangesAsync();
            Assert.That(await sender.Send(new SubmitBookRequest(other.Id, null, null, isbn)), Is.True);
            var author = await DbDataCreator.CreateAuthorAsync(db);
            var category = await DbDataCreator.CreateCategoryAsync(db);

            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
            var admin = new AppUser("Librarian", "librarian@example.test");
            await users.CreateAsync(admin, "ValidPassword123!");
            await roles.CreateAsync(new AppRole { Name = RoleNamesConstants.Admin });
            await users.AddToRoleAsync(admin, RoleNamesConstants.Admin);
            client.DefaultRequestHeaders.Remove("Cookie");
            client.DefaultRequestHeaders.Remove("Origin");
            client.DefaultRequestHeaders.Add("Origin", "http://localhost:3001");
            var login = await client.PostAsJsonAsync("/user/authentication",
                new
                {
                    email = admin.Email,
                    password = "ValidPassword123!"
                });
            client.DefaultRequestHeaders.Add("Cookie", login.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);

            var page = await client.GetFromJsonAsync<JsonElement>(url);
            var requests = page.GetProperty("items");
            Assert.That(requests.GetArrayLength(), Is.EqualTo(2));
            Assert.That(requests[0].GetProperty("title").GetString(), Is.EqualTo("Requested book"));
            var createPath = $"{url}/{requests[0].GetProperty("id").GetGuid()}/create";
            var existingPath = $"{url}/{requests[1].GetProperty("id").GetGuid()}/existing";
            var missing = await client.PostAsync($"{existingPath}/{Guid.NewGuid()}", null);
            Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            using var incomplete = new MultipartFormDataContent();
            Assert.That((await client.PostAsync(createPath, incomplete)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await db.BookRequests.CountAsync(), Is.EqualTo(2));
            Assert.That(await db.Notifications.AnyAsync(), Is.False);

            async Task<HttpResponseMessage> CreateAsync(string target)
            {
                using var form = new MultipartFormDataContent
                {
                    { new StringContent("Final title"), "title" },
                    { new StringContent("Description"), "description" },
                    { new StringContent(isbn), "isbn" },
                    { new StringContent(author.Id.ToString()), "authorIds[0]" },
                    { new StringContent(category.Id.ToString()), "categoryIds[0]" },
                    { new ByteArrayContent([1, 2, 3]), "image", "cover.png" }
                };
                return await client.PostAsync(target, form);
            }

            var outcomes = await Task.WhenAll(CreateAsync(createPath), CreateAsync(createPath));
            Assert.That(outcomes.Select(r => r.StatusCode), Is.EquivalentTo(
                new[] { HttpStatusCode.NoContent, HttpStatusCode.Conflict }));
            var book = await db.Books.SingleAsync();
            Assert.That(book.Isbn, Is.EqualTo(isbn));
            var duplicate = await CreateAsync($"{url}/{requests[1].GetProperty("id").GetGuid()}/create");
            Assert.That(duplicate.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            var reason = await duplicate.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(reason.GetProperty("errorCode").GetInt32(), Is.EqualTo((int)ApiErrorCode.RequestedTitleAlreadyExists));
            var search = await client.PostAsJsonAsync("/graphql", new
            {
                query = "{ books(search: \"978-0-306-40615-7\", take: 10) { items { id } } }"
            });
            var results = await search.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(results.GetProperty("data").GetProperty("books").GetProperty("items")[0].GetProperty("id")
                .GetGuid(), Is.EqualTo(book.Id));
            var linked = await client.PostAsync($"{existingPath}/{book.Id}", null);
            Assert.That(linked.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(await db.Books.CountAsync(), Is.EqualTo(1));
            Assert.That(await db.BookRequests.AnyAsync(), Is.False);
            var notices = await db.Notifications.ToListAsync();
            Assert.That(notices.Select(n => n.ToUserId), Is.EquivalentTo(new[] { _currentUser.Id, other.Id }));
            foreach (var notice in notices)
            {
                Assert.That(notice.Description, Does.StartWith("book-request:"));
                var payload = JsonSerializer.Deserialize<JsonElement>(notice.Description["book-request:".Length..]);
                Assert.That(payload.GetProperty("bookId").GetGuid(), Is.EqualTo(book.Id));
                Assert.That(payload.GetProperty("title").GetString(), Is.EqualTo(book.Title));
                Assert.That(payload.GetProperty("alreadyAdded").GetBoolean(), Is.EqualTo(notice.ToUserId == other.Id));
            }
        }, web => web.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string>
        {
            ["AdminAddress"] = "http://localhost:3001"
        })));
    }
}
