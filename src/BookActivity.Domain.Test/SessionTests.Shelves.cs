using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookActivity.Common.Test;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    private const string ShelvesUrl = "/shelves";

    [Test]
    public async Task ProfileShelvesFilterOrderCoversAndPagesByViewer()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await DbDataCreator.CreateBookAsync(db, title: "Secret title");
            var cookie = await Login(client);

            async Task<Guid> Create(object input)
            {
                var response = await client.PostAsJsonAsync(ShelvesUrl, input);
                response.EnsureSuccessStatusCode();
                return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            }

            var hidden = await Create(new
            {
                name = "Private",
                bookId = book.Id
            });
            var visible = await Create(new
            {
                name = "Public",
                isPublic = true
            });
            foreach (var title in new[] { "D", "C", "B", "A" })
            {
                var item = await DbDataCreator.CreateBookAsync(db, title: title, authorIds: [], categoryIds: []);
                (await client.PutAsync($"{ShelvesUrl}/{visible}/books/{item.Id}", null)).EnsureSuccessStatusCode();
            }

            var order = new[] { hidden.ToString(), "Finished", visible.ToString(), "Reading", "Want to read" };
            (await client.PutAsJsonAsync("/shelves/order", order.Append("All"))).EnsureSuccessStatusCode();
            var url = $"{ShelvesUrl}/{visible}";
            (await client.PutAsJsonAsync(url, new
            {
                name = "Renamed"
            })).EnsureSuccessStatusCode();
            var layout = await client.GetFromJsonAsync<JsonElement>("/shelves/layout");
            Assert.That(layout.GetProperty("shelves").EnumerateArray().Select(s => s.GetProperty("isPublic").GetBoolean()),
                Is.EqualTo(new[] { false, true }));

            async Task<JsonElement> Profile(Guid userId)
            {
                var query = $$"""
                    query($userId: UUID!) {
                      profileShelves(userId: $userId) {
                        order shelves { id name isPublic count books { id title coverUrl openLibraryCoverId } }
                      }
                      hidden: profileShelfBooks(userId: $userId, shelfId: "{{hidden}}", skip: 0, take: 10) {
                        totalCount items { id title }
                      }
                      visible: profileShelfBooks(userId: $userId, shelfId: "{{visible}}", skip: 3, take: 10) {
                        totalCount items { id title coverUrl openLibraryCoverId }
                      }
                      wantedBooks(userId: $userId) { totalCount }
                    }
                    """;
                var response = await client.PostAsJsonAsync("/graphql", new
                {
                    query,
                    variables = new
                    {
                        userId
                    }
                });
                var json = await response.Content.ReadFromJsonAsync<JsonElement>();
                Assert.That(json.TryGetProperty("errors", out _), Is.False, json.ToString());
                return json.GetProperty("data");
            }

            var owner = await Profile(_currentUser.Id);
            const string profileShelves = "profileShelves";
            Assert.That(owner.GetProperty(profileShelves).GetProperty("order").Deserialize<string[]>(), Is.EqualTo(order));
            Assert.That(owner.GetProperty("hidden").GetProperty("totalCount").GetInt32(), Is.EqualTo(1));
            client.DefaultRequestHeaders.Remove("Cookie");
            var guest = await Profile(_currentUser.Id);
            Assert.That(guest.ToString(), Does.Not.Contain("Secret title").And.Not.Contain(hidden.ToString()));
            Assert.That(guest.GetProperty("hidden").GetProperty("totalCount").GetInt32(), Is.Zero);
            Assert.That(guest.GetProperty("wantedBooks").GetProperty("totalCount").GetInt32(), Is.Zero);
            var profile = guest.GetProperty(profileShelves);
            Assert.That(profile.GetProperty("order").Deserialize<string[]>(), Is.EqualTo(order.Skip(1)));
            var preview = profile.GetProperty("shelves").EnumerateArray().Single();
            Assert.That(preview.GetProperty("id").GetString(), Is.EqualTo(visible.ToString()));
            Assert.That(preview.GetProperty("name").GetString(), Is.EqualTo("Renamed"));
            Assert.That(preview.GetProperty("count").GetInt32(), Is.EqualTo(4));
            Assert.That(preview.GetProperty("books").EnumerateArray().Select(b => b.GetProperty("title").GetString()),
                Is.EqualTo(new[] { "A", "B", "C" }));
            var page = guest.GetProperty("visible");
            Assert.That(page.GetProperty("totalCount").GetInt32(), Is.EqualTo(4));
            var last = page.GetProperty("items").EnumerateArray().Single();
            Assert.That(last.GetProperty("title").GetString(), Is.EqualTo("D"));
            var wrongProfile = await Profile(Guid.NewGuid());
            Assert.That(wrongProfile.GetProperty("visible").GetProperty("totalCount").GetInt32(), Is.Zero);

            client.DefaultRequestHeaders.Add("Cookie", cookie);
            (await client.PutAsJsonAsync(url, new
            {
                name = "Renamed",
                isPublic = false
            })).EnsureSuccessStatusCode();
            client.DefaultRequestHeaders.Remove("Cookie");
            var revoked = await Profile(_currentUser.Id);
            Assert.That(revoked.GetProperty("visible").GetProperty("totalCount").GetInt32(), Is.Zero);
            Assert.That(revoked.GetProperty(profileShelves).GetProperty("shelves").GetArrayLength(), Is.Zero);

            client.DefaultRequestHeaders.Add("Cookie", cookie);
            (await client.PutAsJsonAsync(url, new
            {
                name = "Restored",
                isPublic = true
            })).EnsureSuccessStatusCode();
            client.DefaultRequestHeaders.Remove("Cookie");
            var restored = await Profile(_currentUser.Id);
            Assert.That(restored.GetProperty("visible").GetProperty("totalCount").GetInt32(), Is.EqualTo(4));
        });
    }

    [Test]
    public async Task AllTabKeepsItsPositionAcrossLegacyUpdatesAndShelfDeletion()
    {
        await WithApi(async (client, _) =>
        {
            await Login(client);
            const string layoutUrl = "/shelves/layout";
            const string orderUrl = "/shelves/order";
            const string index = "allIndex";
            var layout = await client.GetFromJsonAsync<JsonElement>(layoutUrl);
            Assert.That(layout.GetProperty(index).GetInt32(), Is.Zero);

            var response = await client.PostAsJsonAsync(ShelvesUrl, new
            {
                name = "Summer"
            });
            response.EnsureSuccessStatusCode();
            var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
            var order = new[] { id, "Finished", "All", "Reading", "Want to read" };
            (await client.PutAsJsonAsync(orderUrl, order)).EnsureSuccessStatusCode();
            layout = await client.GetFromJsonAsync<JsonElement>(layoutUrl);
            Assert.That(layout.GetProperty(index).GetInt32(), Is.EqualTo(2));
            Assert.That(layout.GetProperty("order").Deserialize<string[]>(), Is.EqualTo(order.Where(key => key != "All")));

            var duplicate = await client.PutAsJsonAsync(orderUrl, order.Append("All"));
            Assert.That(duplicate.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            var legacy = new[] { "Reading", id, "Finished", "Want to read" };
            (await client.PutAsJsonAsync(orderUrl, legacy)).EnsureSuccessStatusCode();
            (await client.DeleteAsync($"{ShelvesUrl}/{id}")).EnsureSuccessStatusCode();
            layout = await client.GetFromJsonAsync<JsonElement>(layoutUrl);
            Assert.That(layout.GetProperty(index).GetInt32(), Is.EqualTo(1));
            Assert.That(layout.GetProperty("order").Deserialize<string[]>(), Is.EqualTo(legacy.Where(key => key != id)));
        });
    }

    [Test]
    public async Task LibraryLayoutPreservesOrderRejectsForeignIdsAndLimitsConcurrentCreates()
    {
        await WithApi(async (client, _) =>
        {
            await Login(client);
            for (var index = 0; index < 9; index++)
                (await client.PostAsJsonAsync(ShelvesUrl, new
                {
                    name = $"Shelf {index}"
                })).EnsureSuccessStatusCode();

            var creations = await Task.WhenAll(Enumerable.Range(0, 2)
                .Select(i => client.PostAsJsonAsync(ShelvesUrl, new { name = $"Last {i}" })));
            Assert.That(creations.Count(c => c.IsSuccessStatusCode), Is.EqualTo(1));
            var error = await creations.Single(c => !c.IsSuccessStatusCode).Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(error.GetProperty("errorCode").GetInt32(), Is.EqualTo(4206));

            var layout = await client.GetFromJsonAsync<JsonElement>("/shelves/layout");
            var order = layout.GetProperty("order").Deserialize<string[]>();
            Assert.That(order, Has.Length.EqualTo(13));
            Assert.That(order.Take(3), Is.EqualTo(new[] { "Reading", "Finished", "Want to read" }));
            Array.Reverse(order);
            (await client.PutAsJsonAsync("/shelves/order", order)).EnsureSuccessStatusCode();
            (await client.PutAsJsonAsync($"/shelves/{order[0]}", new
            {
                name = " New name "
            })).EnsureSuccessStatusCode();
            foreach (var bad in new[] { "All", order[1], Guid.NewGuid().ToString() })
            {
                var invalid = order.ToArray();
                invalid[0] = bad;
                Assert.That((await client.PutAsJsonAsync("/shelves/order", invalid)).IsSuccessStatusCode, Is.False);
            }

            layout = await client.GetFromJsonAsync<JsonElement>("/shelves/layout");
            Assert.That(layout.GetProperty("order").Deserialize<string[]>(), Is.EqualTo(order));
            Assert.That(layout.GetProperty("shelves").EnumerateArray()
                .Single(s => s.GetProperty("id").GetString() == order[0]).GetProperty("name").GetString(), Is.EqualTo("New name"));
            (await client.DeleteAsync($"/shelves/{order[0]}")).EnsureSuccessStatusCode();
            layout = await client.GetFromJsonAsync<JsonElement>("/shelves/layout");
            Assert.That(layout.GetProperty("order").Deserialize<string[]>(), Is.EqualTo(order.Skip(1)));
        });
    }

    [Test]
    public async Task ShelvesArePrivateAndRejectInvalidNames()
    {
        await WithApi(async (client, services) =>
        {
            Assert.That((await client.GetAsync(ShelvesUrl)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            await Login(client);
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var other = new AppUser("OtherReader", "other@example.test");
            db.Users.Add(other);
            await db.SaveChangesAsync();
            var shelf = new BookShelf { UserId = other.Id, Name = "Private", CreatedAt = DateTime.UtcNow };
            shelf.Items.Add(new BookShelfItem { BookId = book.Id });
            db.BookShelves.Add(shelf);
            await db.SaveChangesAsync();

            foreach (var name in new[] { "  ", "Two\nlines", new string('a', BookShelf.MaxNameLength + 1) })
            {
                var invalid = await client.PostAsJsonAsync(ShelvesUrl, new
                {
                    name
                });
                Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
                var error = await invalid.Content.ReadFromJsonAsync<JsonElement>();
                Assert.That(error.GetProperty("errorCode").GetInt32(), Is.EqualTo(4204));
            }

            var url = $"{ShelvesUrl}/{shelf.Id}";
            Assert.That(await client.GetFromJsonAsync<JsonElement[]>(ShelvesUrl), Is.Empty);
            Assert.That((await client.GetAsync($"{url}/books")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That((await client.PutAsJsonAsync(url, new
            {
                name = "Other"
            })).StatusCode,
                Is.EqualTo(HttpStatusCode.NotFound));
            var itemUrl = $"{url}/books/{book.Id}";
            Assert.That((await client.PutAsync(itemUrl, null)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That((await client.DeleteAsync(itemUrl)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            var missing = await client.DeleteAsync(url);
            Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            var missingError = await missing.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(missingError.GetProperty("errorCode").GetInt32(), Is.EqualTo(4205));
            Assert.That(await db.BookShelves.CountAsync(), Is.EqualTo(1));
            Assert.That(await db.BookShelfItems.AnyAsync(i => i.ShelfId == shelf.Id && i.BookId == book.Id), Is.True);
        });
    }

    [Test]
    public async Task ShelvesAllowTheSameUnreadBookAndPreserveReadingAfterRemoval()
    {
        await WithApi(async (client, services) =>
        {
            await Login(client);
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var first = await client.PostAsJsonAsync(ShelvesUrl, new
            {
                name = "  Summer ",
                bookId = book.Id
            });
            first.EnsureSuccessStatusCode();
            var second = await client.PostAsJsonAsync(ShelvesUrl, new
            {
                name = "Classics"
            });
            second.EnsureSuccessStatusCode();
            var listUrl = $"{ShelvesUrl}?bookId={book.Id}";
            var shelves = await client.GetFromJsonAsync<JsonElement[]>(listUrl);
            Assert.That(shelves.Select(s => s.GetProperty("name").GetString()),
                Is.EqualTo(new[] { "Summer", "Classics" }));
            Assert.That(shelves.Select(s => s.GetProperty("containsBook").GetBoolean()),
                Is.EqualTo(new[] { true, false }));

            var firstUrl = $"{ShelvesUrl}/{shelves[0].GetProperty("id").GetGuid()}";
            var secondUrl = $"{ShelvesUrl}/{shelves[1].GetProperty("id").GetGuid()}/books";
            var missing = await client.PutAsync($"{secondUrl}/{Guid.NewGuid()}", null);
            Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            var error = await missing.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(error.GetProperty("errorCode").GetInt32(), Is.EqualTo((int)ApiErrorCode.RequestedBookMissing));
            var itemUrl = $"{secondUrl}/{book.Id}";
            var adds = await Task.WhenAll(client.PutAsync(itemUrl, null), client.PutAsync(itemUrl, null));
            Assert.That(adds.Select(a => a.StatusCode), Is.All.EqualTo(HttpStatusCode.NoContent));
            var books = await client.GetFromJsonAsync<JsonElement[]>(secondUrl);
            Assert.That(books.Single().GetProperty("id").GetGuid(), Is.EqualTo(book.Id));
            Assert.That(books[0].GetProperty("coverUrl").GetString(), Does.StartWith($"/api/books/{book.Id}/cover?v="));
            Assert.That(books[0].TryGetProperty("imageDataBase64", out _), Is.False);
            Assert.That(await client.GetFromJsonAsync<JsonElement[]>($"{secondUrl}?skip=1"), Is.Empty);
            Assert.That(await db.BookShelfItems.CountAsync(), Is.EqualTo(2));
            Assert.That(await db.ActiveBooks.AnyAsync(), Is.False);

            db.ActiveBooks.Add(new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.5 });
            await db.SaveChangesAsync();
            Assert.That((await client.DeleteAsync(itemUrl)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(await client.GetFromJsonAsync<JsonElement[]>(secondUrl), Is.Empty);
            Assert.That(await client.GetFromJsonAsync<JsonElement[]>($"{firstUrl}/books"), Has.Length.EqualTo(1));
            Assert.That((await client.DeleteAsync(firstUrl)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(await db.BookShelfItems.AnyAsync(), Is.False);
            Assert.That(await db.Books.AnyAsync(b => b.Id == book.Id), Is.True);
            Assert.That((await db.ActiveBooks.AsNoTracking().SingleAsync()).ReadingFraction, Is.EqualTo(0.5));
        });
    }
}
