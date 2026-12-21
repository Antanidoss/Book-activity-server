using BookActivity.Api.Dna;
using BookActivity.Domain.Dna;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Http.Json;
using BookActivity.Common.Test;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    private const string DnaUrl = "/api/dna";
    private const string ViewerHeader = "X-Expected-User-Id";

    [Test]
    public async Task DnaWorkerPublishesAnalysisViaTheRegisteredApi()
    {
        Guid bookId = default;
        await WithServicesAsync(async (_, db) => bookId = (await DbDataCreator.CreateBookAsync(db)).Id);
        var traits = OpenAiBookAnalyzerTests.UnknownTraits();
        traits["humor"] = new
        {
            score = 5,
            reason = "Ироничный рассказчик."
        };
        using var http = OpenAiBookAnalyzerTests.Client(OpenAiBookAnalyzerTests.Reply(JsonSerializer.Serialize(traits)));
        await WithApi(async (client, _) =>
        {
            await Login(client);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            BookDna dna;
            do
            {
                await Task.Delay(100, timeout.Token);
                dna = await client.GetFromJsonAsync<BookDna>($"{DnaUrl}/books/{bookId}", timeout.Token);
            } while (dna.Traits.Length == 0);

            Assert.That(dna.Traits.Single().Key, Is.EqualTo("humor"));
        }, host => host.ConfigureAppConfiguration(config => config.AddInMemoryCollection(
                new Dictionary<string, string> { ["OpenAI:ApiKey"] = "fake", ["OpenAI:DailyLimit"] = "1" }))
            .ConfigureServices(services => services.AddSingleton(provider =>
                new OpenAiBookAnalyzer(http, provider.GetRequiredService<IConfiguration>()))));
    }

    [Test]
    public async Task DnaIsPrivateAndFeedbackRequiresAFinishedBook()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await DbDataCreator.CreateBookAsync(db);
            var url = $"{DnaUrl}/books/{book.Id}";
            var feedback = url + "/feedback";
            var answer = new
            {
                liked = new[] { "humor" },
                pace = "fast",
                mood = "light"
            };
            Assert.That((await client.GetAsync(DnaUrl)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await client.GetAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await client.PutAsJsonAsync(feedback, answer)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            await Login(client);
            client.DefaultRequestHeaders.Add(ViewerHeader, _currentUser.Id.ToString());
            var other = new AppUser("Other", "other@example.org");
            db.Users.Add(other);
            var otherCopy = new ActiveBook(book.Id, other.Id) { ReadingFraction = 1 };
            db.ActiveBooks.Add(otherCopy);
            db.BookImpressions.Add(new BookImpression { ActiveBookId = otherCopy.Id, Liked = ["style"] });
            var active = new ActiveBook(book.Id, _currentUser.Id);
            db.ActiveBooks.Add(active);
            await db.SaveChangesAsync();
            Assert.That((await client.PutAsJsonAsync(feedback, answer)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            var detail = await client.GetFromJsonAsync<BookDna>(url);
            Assert.That(detail.ViewerId, Is.EqualTo(_currentUser.Id));
            Assert.That(detail.Completed, Is.False);
            Assert.That(detail.Feedback, Is.Null);
            Assert.That(detail.Traits, Is.Empty);
            Assert.That((await client.GetFromJsonAsync<ReaderDna>(DnaUrl)).Completed, Is.Zero);

            active.ReadingFraction = 1;
            await db.SaveChangesAsync();
            client.DefaultRequestHeaders.Remove(ViewerHeader);
            client.DefaultRequestHeaders.Add(ViewerHeader, other.Id.ToString());
            Assert.That((await client.PutAsJsonAsync(feedback, answer)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            client.DefaultRequestHeaders.Remove(ViewerHeader);
            client.DefaultRequestHeaders.Add(ViewerHeader, _currentUser.Id.ToString());
            foreach (var invalid in new[]
            {
                new DnaFeedback([], null, null), new DnaFeedback(["unknown"], null, null),
                new DnaFeedback(["humor", "humor"], null, null), new DnaFeedback([], "quick", "mixed"),
                new DnaFeedback([], null, "other"), new DnaFeedback(null, "steady", null)
            })
            {
                var response = await client.PutAsJsonAsync(feedback, invalid);
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            }

            Assert.That((await client.PutAsJsonAsync(feedback, answer)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            var updated = new DnaFeedback(["choices"], null, "mixed");
            (await client.PutAsJsonAsync(feedback, updated)).EnsureSuccessStatusCode();
            detail = await client.GetFromJsonAsync<BookDna>(url);
            Assert.That(detail.Feedback.Liked, Is.EqualTo(updated.Liked));
            Assert.That(detail.Feedback.Mood, Is.EqualTo(updated.Mood));
            Assert.That(detail.Feedback.Pace, Is.Null);
            Assert.That(await db.BookImpressions.CountAsync(), Is.EqualTo(2));
            Assert.That((await client.GetAsync($"{DnaUrl}/books/{Guid.NewGuid()}")).StatusCode,
                Is.EqualTo(HttpStatusCode.NotFound));
        });
    }

    [Test]
    public async Task DnaCountsFavoritesOnceAndDoesNotInferUnknownTraits()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            await Login(client);
            var first = await DbDataCreator.CreateBookAsync(db, "First");
            var second = await DbDataCreator.CreateBookAsync(db, "Second", authorIds: [], categoryIds: []);
            var low = await DbDataCreator.CreateBookAsync(db, "Low", authorIds: [], categoryIds: []);
            var next = await DbDataCreator.CreateBookAsync(db, "Next", authorIds: [], categoryIds: []);
            var reading = new ActiveBook(first.Id, _currentUser.Id) { ReadingFraction = 1 };
            db.ActiveBooks.Add(reading);
            db.ActiveBooks.Add(new ActiveBook(second.Id, _currentUser.Id) { ReadingFraction = 1 });
            foreach (var book in new[] { second, low })
            {
                db.ActiveBooks.Add(new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 1 });
            }

            db.BookOpinions.AddRange(new BookOpinion(5, "great", _currentUser.Id, first.Id),
                new BookOpinion(4, "good", _currentUser.Id, second.Id),
                new BookOpinion(2, "weak", _currentUser.Id, low.Id));
            foreach (var book in new[] { first, low, next })
            {
                var analysis = new BookAnalysis { BookId = book.Id };
                analysis.Complete(book.TimeOfUpdate, [new DnaTrait("characters", 4, "Сложный герой.")]);
                db.BookAnalyses.Add(analysis);
            }

            await db.SaveChangesAsync();
            reading.ReadingNumber = 2;
            reading.ReadingFraction = 0;
            await db.SaveChangesAsync();
            var profile = await client.GetFromJsonAsync<ReaderDna>(DnaUrl);
            Assert.That(profile.Completed, Is.EqualTo(3));
            Assert.That(profile.Favorites, Is.EqualTo(2));
            var trait = profile.Traits.Single();
            Assert.That(trait.Count, Is.EqualTo(1));
            Assert.That(trait.Total, Is.EqualTo(1));
            Assert.That(trait.Examples.Single().Id, Is.EqualTo(first.Id));
            Assert.That(trait.Examples[0].Grade, Is.EqualTo(5));
            Assert.That(profile.Recommendation.Id, Is.EqualTo(next.Id));
            var detail = await client.GetFromJsonAsync<BookDna>($"{DnaUrl}/books/{next.Id}");
            Assert.That(detail.Match, Is.EqualTo(75));
            Assert.That(detail.SharedTraits, Is.EqualTo(new[] { "characters" }));
            Assert.That(detail.Match, Is.EqualTo(profile.Recommendation.Match));
            Assert.That(detail.Traits.Single().Reason, Is.EqualTo("Сложный герой."));
            Assert.That((await client.GetFromJsonAsync<BookDna>($"{DnaUrl}/books/{first.Id}")).Match, Is.Null);

            client.DefaultRequestHeaders.Add(ViewerHeader, _currentUser.Id.ToString());
            var input = new DnaFeedback(["characters", "style"], "slow", null);
            (await client.PutAsJsonAsync($"{DnaUrl}/books/{second.Id}/feedback", input)).EnsureSuccessStatusCode();
            next.Description = "Edited";
            await db.SaveChangesAsync();
            profile = await client.GetFromJsonAsync<ReaderDna>(DnaUrl);
            Assert.That(profile.Traits[0].Count, Is.EqualTo(2));
            Assert.That(profile.Traits[1].Key, Is.EqualTo("style"));
            Assert.That(profile.Recommendation, Is.Null);
        });
    }
}
