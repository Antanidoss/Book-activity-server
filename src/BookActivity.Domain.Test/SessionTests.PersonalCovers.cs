using System.IO.Pipelines;
using System.Net;
using System.Net.Http.Json;
using BookActivity.Common.Test;
using BookActivity.Domain.Commands.Shelves;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Newtonsoft.Json.Linq;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    private static Task<byte[]> CoverFixture(string name) =>
        File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "PostImages", name));

    [Test]
    public async Task PersonalCoverCannotOutliveLastShelfRemovedDuringUpload()
    {
        await WithApi(async (client, services) =>
        {
            await Login(client);
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var jpeg = await CoverFixture("grayscale.jpg");
            (await client.PostAsJsonAsync("/shelves", new
            {
                name = "Shelf",
                bookId = book.Id,
                isPublic = true
            }))
                .EnsureSuccessStatusCode();
            var shelfId = await db.BookShelves.Select(s => s.Id).SingleAsync();
            var path = $"/api/personal-covers/{book.Id}";
            using var form = new MultipartFormDataContent { { new ByteArrayContent(jpeg), "image", "book.jpg" } };
            (await client.PutAsync(path, form)).EnsureSuccessStatusCode();
            (await client.PutAsJsonAsync($"/user/wanted-books/{book.Id}", false)).EnsureSuccessStatusCode();
            var query = $$"""
                { profileShelves(userId: "{{_currentUser.Id}}") { shelves { books { personalCoverUrl } } } }
                """;
            using var response = await client.PostAsJsonAsync("/graphql", new
            {
                query
            });
            var json = JObject.Parse(await response.Content.ReadAsStringAsync());
            var url = (string)json.SelectTokens("$.data..personalCoverUrl").Single();
            Assert.That(url, Does.StartWith(path));

            var pipe = new Pipe();
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var file = new Mock<IFormFile>();
            file.SetupGet(f => f.Length).Returns(jpeg.Length);
            file.Setup(f => f.OpenReadStream()).Returns(() =>
            {
                opened.SetResult();
                return pipe.Reader.AsStream();
            });

            var sender = scope.ServiceProvider.GetRequiredService<ISender>();
            var upload = sender.Send(new ChangePersonalCover(_currentUser.Id, book.Id, file.Object));
            await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
            (await client.DeleteAsync($"/shelves/{shelfId}")).EnsureSuccessStatusCode();
            await pipe.Writer.WriteAsync(jpeg);
            await pipe.Writer.CompleteAsync();
            Assert.That(await upload, Is.Null);
            Assert.That(await db.PersonalBookCovers.AnyAsync(), Is.False);
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
    }

    [Test]
    public async Task PersonalCoverIsPrivateAndSurvivesStartingTheBook()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var jpeg = await CoverFixture("grayscale.jpg");
            var catalog = await CoverFixture("progressive.jpg");
            var book = await DbDataCreator.CreateBookAsync(db, imageData: catalog);
            var path = $"/api/personal-covers/{book.Id}";
            var plan = $"/user/wanted-books/{book.Id}";

            async Task<HttpResponseMessage> Upload(byte[] data)
            {
                using var form = new MultipartFormDataContent { { new ByteArrayContent(data), "image", "cover.jpg" } };
                return await client.PutAsync(path, form);
            }

            async Task<string> Cover(bool signedIn = true)
            {
                var library = signedIn
                    ? "libraryPage(skip: 0 take: 10 sort: CREATED_DESC) { items { book { personalCoverUrl } } }"
                    : "";
                var query = $$"""
                    {
                      bookDetails(bookId: "{{book.Id}}") { coverUrl personalCoverUrl }
                      wantedBooks(userId: "{{_currentUser.Id}}" skip: 0 take: 10) { items { personalCoverUrl } }
                      {{library}}
                    }
                    """;
                using var response = await client.PostAsJsonAsync("/graphql", new
                {
                    query
                });
                var json = JObject.Parse(await response.Content.ReadAsStringAsync());
                Assert.That(json["errors"], Is.Null, json.ToString());
                var details = json["data"]["bookDetails"].Single();
                Assert.That((string)details["coverUrl"], Does.StartWith($"/api/books/{book.Id}/cover?"));
                var url = (string)details["personalCoverUrl"];
                foreach (var token in json.SelectTokens("$.data..personalCoverUrl"))
                {
                    Assert.That((string)token, Is.EqualTo(url));
                }

                return url;
            }

            Assert.That((await Upload(jpeg)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            var cookie = await Login(client);
            Assert.That((await Upload(jpeg)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            (await client.PutAsJsonAsync(plan, true)).EnsureSuccessStatusCode();
            (await Upload(jpeg)).EnsureSuccessStatusCode();
            var url = await Cover();
            Assert.That(url, Does.StartWith(path));
            using var image = await client.GetAsync(url);
            image.EnsureSuccessStatusCode();
            Assert.That(image.Headers.CacheControl.NoStore, Is.True);
            Assert.That(await image.Content.ReadAsByteArrayAsync(), Is.Not.Empty.And.Not.EqualTo(catalog));
            Assert.That(image.Content.Headers.ContentType.MediaType, Is.EqualTo("image/jpeg"));
            Assert.That((await Upload([1, 2, 3])).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await Cover(), Is.EqualTo(url));

            client.DefaultRequestHeaders.Remove("Cookie");
            Assert.That(await Cover(false), Is.Null);
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            var other = new AppUser("OtherReader", "other@example.test");
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            Assert.That((await manager.CreateAsync(other, "ValidPassword123!")).Succeeded, Is.True);
            using var login = await client.PostAsJsonAsync("/user/authentication",
                new
                {
                    email = other.Email,
                    password = "ValidPassword123!"
                });
            login.EnsureSuccessStatusCode();
            client.DefaultRequestHeaders.Add("Cookie", login.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
            (await client.PutAsJsonAsync(plan, true)).EnsureSuccessStatusCode();
            Assert.That(await Cover(), Is.Null);
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            (await Upload(jpeg)).EnsureSuccessStatusCode();
            Assert.That(await Cover(), Is.Not.Null.And.Not.EqualTo(url));
            (await client.DeleteAsync(path)).EnsureSuccessStatusCode();
            Assert.That(await Cover(), Is.Null);

            client.DefaultRequestHeaders.Remove("Cookie");
            client.DefaultRequestHeaders.Add("Cookie", cookie);
            (await client.PostAsJsonAsync(CompletedEndpoint, book.Id)).EnsureSuccessStatusCode();
            Assert.That(await Cover(), Is.EqualTo(url));
            (await Upload(jpeg)).EnsureSuccessStatusCode();
            var replaced = await Cover();
            Assert.That(replaced, Is.Not.Null.And.Not.EqualTo(url));
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(await client.GetByteArrayAsync($"/api/books/{book.Id}/cover"), Is.EqualTo(catalog));
            var id = await db.ActiveBooks.Where(a => a.UserId == _currentUser.Id).Select(a => a.Id).SingleAsync();
            (await client.DeleteAsync($"/activeBook/remove?activeBookId={id}")).EnsureSuccessStatusCode();
            Assert.That((await client.GetAsync(replaced)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(await Cover(), Is.Null);
        });
    }
}
