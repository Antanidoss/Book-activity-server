using BookActivity.Common.Test;
using BookActivity.Domain.Dna;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    private static async Task<Book> StyleBook(IDbContext db, string title, string group, int[] scores,
        params string[] formats)
    {
        var book = await DbDataCreator.CreateBookAsync(db, title, authorIds: [], categoryIds: []);
        var analysis = new BookAnalysis { BookId = book.Id };
        analysis.Complete(book.TimeOfUpdate, [], [], new ReadingStyle([group], scores, formats));
        db.BookAnalyses.Add(analysis);
        await db.SaveChangesAsync();
        return book;
    }

    [Test]
    public async Task ReadingStyleCombinesOnlyDistinctFinishedReadersAndKeepsPrivateFeedbackEditable()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await StyleBook(db, "Спроси маму", "business", [5, 0, 0, 4, 0], "dialogues");
            var url = $"{DnaUrl}/books/{book.Id}";
            var save = url + "/feedback";
            var mine = new ActiveBook(book.Id, _currentUser.Id);
            db.ActiveBooks.Add(mine);
            var first = new AppUser("Another", "another@example.com");
            var second = new AppUser("Second", "second@example.com");
            db.Users.AddRange(first, second);
            foreach (var reader in new[] { first, first, second })
            {
                var copy = new ActiveBook(book.Id, reader.Id) { ReadingFraction = 1 };
                db.ActiveBooks.Add(copy);
                db.BookImpressions.Add(new BookImpression
                {
                    ActiveBookId = copy.Id,
                    Liked = ["methods"],
                    Mood = "sad",
                    StyleRatings = [reader == first ? 1 : 2, 1, 0, 0, 0]
                });
            }

            await db.SaveChangesAsync();
            await Login(client);
            var initial = await client.GetFromJsonAsync<BookDna>(url + "?adaptive=true");
            Assert.That(initial.Feedback, Is.Null);
            Assert.That(initial.Traits, Is.Empty);
            Assert.That(initial.Groups, Is.EqualTo(new[] { "business" }));
            Assert.That(initial.Formats, Is.EqualTo(new[] { "dialogues" }));
            Assert.That(initial.Axes, Is.EqualTo(new[]
            {
                new ReadingAxis("application", 5, "ai"), new ReadingAxis("illustration", 4, "ai")
            }));

            var input = new
            {
                liked = Array.Empty<string>(),
                ratings = new
                {
                    application = 2,
                    focus = 5
                }
            };
            client.DefaultRequestHeaders.Add(ViewerHeader, first.Id.ToString());
            Assert.That((await client.PutAsJsonAsync(save, input)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            client.DefaultRequestHeaders.Remove(ViewerHeader);
            client.DefaultRequestHeaders.Add(ViewerHeader, _currentUser.Id.ToString());
            Assert.That((await client.PutAsJsonAsync(save, input)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            mine.ReadingFraction = 1;
            await db.SaveChangesAsync();
            (await client.PutAsJsonAsync(save, input)).EnsureSuccessStatusCode();

            var legacy = await client.GetFromJsonAsync<BookDna>(url);
            Assert.That(legacy.Feedback?.Ratings, Is.Null);
            url += "?adaptive=true";
            var detail = await client.GetFromJsonAsync<BookDna>(url);
            Assert.That(detail.Axes.First(), Is.EqualTo(new ReadingAxis("application", 2, "readers")));
            Assert.That(detail.Axes.Length, Is.EqualTo(2));
            Assert.That(detail.Feedback.Ratings["focus"], Is.EqualTo(5));
            Assert.That(detail.Feedback.Ratings.ContainsKey("difficulty"), Is.False);
            Assert.That(detail.Feedback.Mood, Is.Null);

            (await client.PutAsJsonAsync(save, new
            {
                liked = new[] { "cases" }
            })).EnsureSuccessStatusCode();
            Assert.That((await client.GetFromJsonAsync<BookDna>(url)).Feedback.Ratings["application"], Is.EqualTo(2));
            (await client.PutAsJsonAsync(save, new
            {
                liked = Array.Empty<string>(),
                ratings = new
                {
                    application = 1,
                    difficulty = 4
                }
            })).EnsureSuccessStatusCode();
            detail = await client.GetFromJsonAsync<BookDna>(url);
            Assert.That(detail.Axes.First().Score, Is.EqualTo(1));
            Assert.That(detail.Axes[1], Is.EqualTo(new ReadingAxis("difficulty", 1, "readers")));
            Assert.That(detail.Feedback.Ratings.ContainsKey("focus"), Is.False);

            var clear = new
            {
                liked = Array.Empty<string>(),
                ratings = new
                {
                }
            };
            var laterCopy = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 1 };
            db.ActiveBooks.Add(laterCopy);
            db.BookImpressions.Add(new BookImpression
            {
                ActiveBookId = laterCopy.Id,
                Liked = [],
                StyleRatings = [1, 0, 0, 0, 0]
            });
            await db.SaveChangesAsync();
            (await client.PutAsJsonAsync(save, clear)).EnsureSuccessStatusCode();
            detail = await client.GetFromJsonAsync<BookDna>(url);
            Assert.That(detail.Axes, Is.EqualTo(initial.Axes));
            Assert.That(detail.Feedback, Is.Null);
        });
    }

    [Test]
    public async Task ReadingStyleValidatesScaleAndBookTypeBeforeSaving()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await StyleBook(db, "Наука", "science", [0, 4, 0, 0, 0]);
            db.ActiveBooks.Add(new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 1 });
            await db.SaveChangesAsync();
            await Login(client);
            client.DefaultRequestHeaders.Add(ViewerHeader, _currentUser.Id.ToString());
            var url = $"{DnaUrl}/books/{book.Id}";
            foreach (var (key, value) in new[] { ("guidance", 0), ("difficulty", 6), ("focus", 4), ("other", 2) })
            {
                var invalid = new
                {
                    liked = new[] { "depth" },
                    ratings = new Dictionary<string, int> { [key] = value }
                };
                var response = await client.PutAsJsonAsync(url + "/feedback", invalid);
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            }

            Assert.That((await client.GetFromJsonAsync<BookDna>(url)).Feedback, Is.Null);
        });
    }

    [Test]
    public async Task ReadingStyleMatchesAcrossTopicsUsingWeightsPersonalRatingsAndTwoSharedAxes()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var first = await StyleBook(db, "Business", "business", [1, 0, 5, 0, 5]);
            var second = await StyleBook(db, "Science", "science", [1, 0, 1, 0, 0]);
            var candidate = await StyleBook(db, "Technology", "technology", [5, 0, 5, 0, 0]);
            var partial = await StyleBook(db, "Single", "technology", [5, 0, 0, 0, 0]);
            var read = new ActiveBook(first.Id, _currentUser.Id) { ReadingFraction = 1 };
            db.ActiveBooks.AddRange(read, new ActiveBook(second.Id, _currentUser.Id) { ReadingFraction = 0.4 });
            db.BookImpressions.Add(new BookImpression
            {
                ActiveBookId = read.Id,
                Liked = [],
                StyleRatings = [5, 0, 0, 0, 0]
            });
            db.BookOpinions.AddRange(new BookOpinion(5, "Read", _currentUser.Id, first.Id),
                new BookOpinion(4, "Started", _currentUser.Id, second.Id));
            await db.SaveChangesAsync();
            await Login(client);
            var profile = await client.GetFromJsonAsync<JsonElement>(DnaUrl);
            var sections = profile.GetProperty("sections").Deserialize<ReaderDnaSection[]>(JsonSerializerOptions.Web);
            Assert.That(sections.Select(s => s.Group), Is.EquivalentTo(new[] { "business", "science" }));
            Assert.That(sections.Single(s => s.Group == "business").Axes.Select(a => a.Score),
                Is.EqualTo(new[] { 5, 5, 5 }));
            Assert.That(sections.Single(s => s.Group == "science").Axes.Select(a => a.Score),
                Is.EqualTo(new[] { 1, 1 }));
            Assert.That(profile.TryGetProperty("styleRecommendation", out _), Is.False);
            async Task<int?> Match(Book book) =>
                (await client.GetFromJsonAsync<BookDna>($"{DnaUrl}/books/{book.Id}?adaptive=true")).StyleMatch;
            Assert.That(await Match(candidate), Is.EqualTo(67));
            Assert.That(await Match(partial), Is.Null);
            Assert.That(await Match(second), Is.Zero);
        });
    }

    [Test]
    public async Task ReadingStyleProfileWeightsEachKnownAxisWithinItsGroupAndPrefersPersonalVotes()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var mixed = await DbDataCreator.CreateBookAsync(db, "Mixed", authorIds: [], categoryIds: []);
            var analysis = new BookAnalysis { BookId = mixed.Id };
            analysis.Complete(mixed.TimeOfUpdate, [], [],
                new ReadingStyle(["business", "science"], [3, 1, 0, 0, 4], []));
            db.BookAnalyses.Add(analysis);
            var started = await StyleBook(db, "Single", "business", [1, 0, 0, 0, 0]);
            db.ActiveBooks.Add(new ActiveBook(started.Id, _currentUser.Id) { ReadingFraction = 0.2 });
            db.BookOpinions.AddRange(new BookOpinion(4, "Read", _currentUser.Id, mixed.Id),
                new BookOpinion(5, "Started", _currentUser.Id, started.Id));
            for (var i = 0; i < 4; i++)
            {
                var userId = _currentUser.Id;
                if (i > 0)
                {
                    var user = new AppUser($"Reader{i}", $"reader{i}@example.org");
                    db.Users.Add(user);
                    userId = user.Id;
                }

                var copy = new ActiveBook(mixed.Id, userId) { ReadingFraction = 1 };
                db.ActiveBooks.Add(copy);
                db.BookImpressions.Add(new BookImpression
                {
                    ActiveBookId = copy.Id,
                    Liked = [],
                    StyleRatings = i == 0 ? [5, 0, 0, 0, 0] : [1, 2, 0, 0, 0]
                });
            }

            await db.SaveChangesAsync();
            await Login(client);
            var profile = await client.GetFromJsonAsync<ReaderDna>(DnaUrl);
            var business = profile.Sections.Single(s => s.Group == "business").Axes;
            Assert.That(business.Select(a => a.Key), Is.EqualTo(new[] { "application", "difficulty", "focus" }));
            Assert.That(business.Select(a => a.Score), Is.EqualTo(new[] { 4, 2, 4 }));
            Assert.That(business.Select(a => a.Total), Is.EqualTo(new[] { 2, 1, 1 }));
            Assert.That(business[0].Examples.Select(e => e.Title), Is.EqualTo(new[] { "Mixed", "Single" }));
            Assert.That(business[1].Examples.Single().Title, Is.EqualTo("Mixed"));
            var science = profile.Sections.Single(s => s.Group == "science").Axes;
            Assert.That(science.Select(a => a.Score), Is.EqualTo(new[] { 5, 2 }));
        });
    }
}
