using System.Net;
using System.Net.Http.Json;
using BookActivity.Common.Test;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using SkiaSharp;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    [Test]
    public void DetailedCoverStillGetsAPreviewWithinTheSizeLimit()
    {
        using var bitmap = new SKBitmap(96, 144);
        var random = new Random(42);
        bitmap.Pixels = Enumerable.Range(0, bitmap.Width * bitmap.Height)
            .Select(_ => new SKColor((uint)random.Next(1 << 24) | 0xff000000)).ToArray();
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);

        var preview = CoverThumbnail.Preview(png.ToArray());

        Assert.That(preview, Is.Not.Null.And.Not.Empty);
        Assert.That(Convert.FromBase64String(preview).Length, Is.LessThanOrEqualTo(4096));
    }

    [Test]
    [Category("FreshDatabase")]
    public Task PreviewBackfillPreservesTheOriginalAndItsVersion() =>
        WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            var original = await CoverFixture("progressive.jpg");
            var book = await DbDataCreator.CreateBookAsync(db, imageData: original);
            var placeholder = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Images",
                "catalog-placeholder.png"));
            var other = await DbDataCreator.CreateBookAsync(db, "Placeholder", "Text", [], [], placeholder);
            var version = BookCover.VersionOf(book.TimeOfCreation, book.TimeOfUpdate);
            await db.Database.MigrateAsync("20261229153547_PersonalBookCovers");
            await BookActivity.Api.Program.MigrateAsync(services);
            db.ChangeTracker.Clear();

            var saved = await db.Books.SingleAsync(b => b.Id == book.Id);
            Assert.That(saved.CoverPreview, Is.Not.Null.And.Not.Empty);
            Assert.That(saved.ImageData, Is.EqualTo(original));
            Assert.That(BookCover.VersionOf(saved.TimeOfCreation, saved.TimeOfUpdate), Is.EqualTo(version));
            Assert.That((await db.Books.SingleAsync(b => b.Id == other.Id)).CoverPreview, Is.EqualTo(""));
        });

    [Test]
    public async Task CatalogReturnsSmallPreviewsWithoutReadingOriginalsAndRefreshesReplacements()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await DbDataCreator.CreateBookAsync(db, imageData: await CoverFixture("progressive.jpg"));
            db.ActiveBooks.Add(new ActiveBook(book.Id, _currentUser.Id));
            await db.SaveChangesAsync();
            await Login(client);

            async Task<string> Preview()
            {
                using var sql = new SqlCapture(db.Database.GetDbConnection().Database);
                const string query = """
                    {
                      books(take: 1) { items { coverPreview } }
                      libraryPicks { items { coverPreview } }
                      libraryPage(skip: 0 take: 1 sort: CREATED_DESC) { items { book { coverPreview } } }
                    }
                    """;
                using var response = await client.PostAsJsonAsync("/graphql", new
                {
                    query
                });
                var result = JObject.Parse(await response.Content.ReadAsStringAsync());
                Assert.That(result["errors"], Is.Null, result.ToString());
                Assert.That(string.Join('\n', sql.Commands), Does.Not.Contain("ImageData"));
                var previews = result.SelectTokens("$.data..coverPreview").Values<string>().ToArray();
                Assert.That(previews, Has.Length.EqualTo(3));
                Assert.That(previews, Is.All.EqualTo(previews[0]));

                return previews[0];
            }

            var first = await Preview();
            var data = Convert.FromBase64String(first);
            Assert.That(data.Length, Is.LessThanOrEqualTo(4096));
            using var codec = SKCodec.Create(new MemoryStream(data));
            Assert.That(codec.EncodedFormat, Is.EqualTo(SKEncodedImageFormat.Webp));
            Assert.That(codec.Info.Width, Is.InRange(1, 96));

            book.ImageData = await CoverFixture("grayscale.jpg");
            await db.SaveChangesAsync();
            Assert.That(await Preview(), Is.Not.Null.And.Not.EqualTo(first));

            book.ImageData = "invalid"u8.ToArray();
            await db.SaveChangesAsync();
            Assert.That(await Preview(), Is.Null);
        });
    }

    [Test]
    public async Task PublicThumbnailReadsTheOriginalOnceAcrossRequests()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await DbDataCreator.CreateBookAsync(db, imageData: await CoverFixture("progressive.jpg"));
            var version = BookCover.VersionOf(book.TimeOfCreation, book.TimeOfUpdate);
            var path = $"/api/books/{book.Id}/cover-300-{version}.webp";

            using var sql = new SqlCapture(db.Database.GetDbConnection().Database);
            var images = await Task.WhenAll(client.GetByteArrayAsync(path), client.GetByteArrayAsync(path));
            Assert.That(images[1], Is.EqualTo(images[0]));
            Assert.That(await client.GetByteArrayAsync(path), Is.EqualTo(images[0]));
            Assert.That(sql.Commands, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task PublicThumbnailIsVersionedProportionalAndIndependentOfTheOriginal()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var jpeg = await CoverFixture("progressive.jpg");
            var book = await DbDataCreator.CreateBookAsync(db, imageData: jpeg);
            var version = BookCover.VersionOf(book.TimeOfCreation, book.TimeOfUpdate);
            var path = $"/api/books/{book.Id}/cover-300-{version}.webp";
            using var original = await client.GetAsync(BookCover.Url(book.Id, book.TimeOfCreation, book.TimeOfUpdate));
            client.DefaultRequestHeaders.IfNoneMatch.Add(original.Headers.ETag);
            using var response = await client.GetAsync(path);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(response.Content.Headers.ContentType.MediaType, Is.EqualTo("image/webp"));
            Assert.That(response.Headers.CacheControl.Public, Is.True);
            Assert.That(response.Headers.CacheControl.MaxAge, Is.EqualTo(TimeSpan.FromDays(365)));
            Assert.That(response.Headers.ETag, Is.Not.EqualTo(original.Headers.ETag));
            Assert.That(response.Headers.Contains("Set-Cookie"), Is.False);
            var bytes = await response.Content.ReadAsByteArrayAsync();
            var source = SKBitmap.DecodeBounds(jpeg);
            using var thumbnail = SKBitmap.Decode(bytes);
            Assert.That(thumbnail.Width, Is.EqualTo(300));
            Assert.That(thumbnail.Height, Is.EqualTo(300d * source.Height / source.Width).Within(0.5));
            Assert.That(bytes.Length, Is.LessThan(jpeg.Length));

            client.DefaultRequestHeaders.IfNoneMatch.Clear();
            await Login(client);
            client.DefaultRequestHeaders.IfNoneMatch.Add(response.Headers.ETag);
            using var cached = await client.GetAsync(path);
            Assert.That(cached.StatusCode, Is.EqualTo(HttpStatusCode.NotModified));
            Assert.That(cached.Headers.Contains("Set-Cookie"), Is.False);

            client.DefaultRequestHeaders.IfNoneMatch.Clear();
            book.ImageData = await CoverFixture("grayscale.jpg");
            await db.SaveChangesAsync();
            using var stale = await client.GetAsync(path);
            Assert.That(stale.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(stale.Headers.CacheControl.NoStore, Is.True);

            var next = BookCover.VersionOf(book.TimeOfCreation, book.TimeOfUpdate);
            var updated = await client.GetByteArrayAsync($"/api/books/{book.Id}/cover-300-{next}.webp");
            Assert.That(SKBitmap.DecodeBounds(updated).Size, Is.EqualTo(SKBitmap.DecodeBounds(book.ImageData).Size));
        });
    }

    [Test]
    public async Task JpegThumbnailKeepsNarrowStrokesDistinct()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            using var source = new SKBitmap(1800, 600);
            using var canvas = new SKCanvas(source);
            using var ink = new SKPaint { Color = SKColors.Black };
            canvas.Clear(SKColors.White);
            // Alternating strokes should each occupy one pixel at the target width.
            for (var x = 0; x < source.Width; x += 12)
            {
                canvas.DrawRect(x, 0, 6, source.Height, ink);
            }

            using var jpeg = source.Encode(SKEncodedImageFormat.Jpeg, 95);
            var book = await DbDataCreator.CreateBookAsync(db, imageData: jpeg.ToArray());
            var version = BookCover.VersionOf(book.TimeOfCreation, book.TimeOfUpdate);
            var data = await client.GetByteArrayAsync($"/api/books/{book.Id}/cover-300-{version}.webp");
            using var image = SKBitmap.Decode(data);
            for (var x = 100; x < 120; x += 2)
            {
                Assert.That(image.GetPixel(x + 1, 50).Red - image.GetPixel(x, 50).Red, Is.GreaterThan(100));
            }
        });
    }

    [Test]
    public async Task PublicThumbnailPreservesWebpAspectRatioAndRejectsUnsafeSources()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            using var source = new SKBitmap(800, 1200);
            source.Erase(SKColors.DarkBlue);
            using var webp = source.Encode(SKEncodedImageFormat.Webp, 90);
            var book = await DbDataCreator.CreateBookAsync(db, imageData: webp.ToArray());

            string PathForBook() =>
                $"/api/books/{book.Id}/cover-300-{BookCover.VersionOf(book.TimeOfCreation, book.TimeOfUpdate)}.webp";

            using var image = SKBitmap.Decode(await client.GetByteArrayAsync(PathForBook()));
            Assert.That(image.Info.Size, Is.EqualTo(new SKSizeI(300, 450)));
            Assert.That(image.GetPixel(150, 225).Blue, Is.EqualTo(SKColors.DarkBlue.Blue).Within(3));

            foreach (var data in new[] { await CoverFixture("6000x4200.png"), "invalid"u8.ToArray() })
            {
                book.ImageData = data;
                await db.SaveChangesAsync();
                using var response = await client.GetAsync(PathForBook());
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
                Assert.That(response.Headers.CacheControl.NoStore, Is.True);
            }
        });
    }

    [Test]
    public async Task BookCoverUrlsArePublicVersionedAndDoNotLoadImagesInLists()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var directory = Path.Combine(AppContext.BaseDirectory, "PostImages");
            var jpeg = await File.ReadAllBytesAsync(Path.Combine(directory, "grayscale.jpg"));
            var book = await DbDataCreator.CreateBookAsync(db, imageData: jpeg);
            var active = new ActiveBook(book.Id, _currentUser.Id);
            db.ActiveBooks.Add(active);
            db.BookNotes.Add(new BookNote("Quote", active.Id) { IsQuote = true });
            db.BookOpinions.Add(new BookOpinion(5, "Review", _currentUser.Id, book.Id));
            db.BookShelves.Add(new BookShelf
            {
                UserId = _currentUser.Id,
                IsPublic = true,
                Name = "Shelf",
                Items = { new BookShelfItem { BookId = book.Id } }
            });
            await db.SaveChangesAsync();

            async Task<string[]> Covers(string field, string bookField)
            {
                var query = $$"""
                    {
                      books(take: 1) { items { cover: {{field}} } }
                      bookById(bookId: "{{book.Id}}") { cover: {{field}} }
                      bookDetails(bookId: "{{book.Id}}") { cover: {{field}} }
                      libraryPicks { items { cover: {{field}} } }
                      profileShelves(userId: "{{_currentUser.Id}}") { shelves { books { cover: {{field}} } } }
                      quotes(take: 1) { items { cover: {{bookField}} } }
                      profileReviews(userId: "{{_currentUser.Id}}") { items { cover: {{bookField}} } }
                    }
                    """;
                using var result = await client.PostAsJsonAsync("/graphql", new
                {
                    query
                });
                var json = JObject.Parse(await result.Content.ReadAsStringAsync());
                Assert.That(json["errors"], Is.Null, json.ToString());
                var covers = json.SelectTokens("$.data..cover").Values<string>().ToArray();
                Assert.That(covers, Has.Length.EqualTo(7));

                return covers;
            }

            const string field = "coverUrl";
            const string bookField = "bookCoverUrl";
            var path = $"/api/books/{book.Id}/cover";
            string url;
            using (var sql = new SqlCapture(db.Database.GetDbConnection().Database))
            {
                var urls = await Covers(field, bookField);
                url = urls[0];
                Assert.That(url, Does.StartWith($"{path}?v="));
                Assert.That(urls, Is.All.EqualTo(url));
                Assert.That(sql.Commands, Is.Not.Empty);
                Assert.That(string.Join('\n', sql.Commands), Does.Not.Contain("ImageData"));
            }

            var legacy = await Covers("imageDataBase64", "bookImageDataBase64");
            Assert.That(legacy, Is.All.EqualTo(Convert.ToBase64String(jpeg)));

            using var first = await client.GetAsync(url);
            Assert.That(await first.Content.ReadAsByteArrayAsync(), Is.EqualTo(jpeg));
            Assert.That(first.Content.Headers.ContentType.MediaType, Is.EqualTo("image/jpeg"));
            Assert.That(first.Headers.GetValues("X-Content-Type-Options"), Does.Contain("nosniff"));
            Assert.That(first.Headers.CacheControl.Public, Is.True);
            Assert.That(first.Headers.CacheControl.MaxAge, Is.EqualTo(TimeSpan.FromDays(365)));
            Assert.That(first.Headers.CacheControl.Extensions.Any(e => e.Name == "immutable"), Is.True);
            Assert.That(first.Headers.ETag, Is.Not.Null);
            await Login(client);
            using (var sql = new SqlCapture(db.Database.GetDbConnection().Database))
            {
                using var signedIn = await client.GetAsync(url);
                Assert.That(signedIn.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(sql.Commands, Has.Count.EqualTo(1), string.Join('\n', sql.Commands));
            }

            client.DefaultRequestHeaders.IfNoneMatch.Add(first.Headers.ETag);
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.NotModified));

            book.ImageData = await File.ReadAllBytesAsync(Path.Combine(directory, "6000x4200.png"));
            await db.SaveChangesAsync();
            var updated = await Covers(field, bookField);
            Assert.That(updated, Is.All.EqualTo(updated[0]));
            Assert.That(updated[0], Is.Not.EqualTo(url));
            using var next = await client.GetAsync(updated[0]);
            Assert.That(next.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(next.Content.Headers.ContentType.MediaType, Is.EqualTo("image/png"));
            Assert.That(next.Headers.ETag, Is.Not.EqualTo(first.Headers.ETag));

            foreach (var unversioned in new[] { url, path, $"{path}?v=invalid" })
            {
                using var response = await client.GetAsync(unversioned);
                Assert.That(response.Headers.CacheControl.NoCache, Is.True);
            }

            book.ImageData = "<svg onload='alert(1)'/>"u8.ToArray();
            await db.SaveChangesAsync();
            Assert.That((await client.GetAsync(path)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That((await client.GetAsync($"/api/books/{Guid.NewGuid()}/cover")).StatusCode,
                Is.EqualTo(HttpStatusCode.NotFound));
        });
    }
}
