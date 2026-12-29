using BookActivity.Api.Dna;
using BookActivity.Common.Test;
using BookActivity.Domain.Dna;
using BookActivity.Domain.Models;
using BookActivity.Initialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System.Net;
using System.Text.Json;

namespace BookActivity.Domain.Test;

public sealed class DnaAnalysisTests : BaseTest
{
    private static readonly IConfiguration Config = new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string> { ["OpenAI:ApiKey"] = "test" }).Build();

    [Test]
    public async Task BackfillsTagsOnceWithoutLosingExistingDnaAndReusesNamesAcrossBooks()
    {
        const string evidence = "Ужасы и городские легенды";
        static string ReplyWithTopic(string topic) => JsonSerializer.Serialize(new
        {
            groups = Array.Empty<string>(),
            traits = Array.Empty<object>(),
            axes = Array.Empty<object>(),
            formats = Array.Empty<object>(),
            tags = new[]
            {
                new { name = "Ужасы", kind = "genre", evidence },
                new { name = "Horror", kind = "genre", evidence },
                new { name = topic, kind = "topic", evidence }
            }
        });

        await WithServicesAsync(async (_, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db, "First", evidence);
            var old = new BookAnalysis { BookId = book.Id };
            old.Complete(book.TimeOfUpdate, [new DnaTrait("tension", 5, "Напряжение.")]);
            db.BookAnalyses.Add(old);
            await db.SaveChangesAsync();
            var json = ReplyWithTopic("Городские легенды");
            using var http = OpenAiBookAnalyzerTests.Client(OpenAiBookAnalyzerTests.Reply(json));
            var handler = new AnalyzeBookHandler(db, new OpenAiBookAnalyzer(http, Config), TimeProvider.System);
            Assert.That(await handler.Handle(new AnalyzeBook(0), default), Is.False);
            Assert.That(await handler.Handle(new AnalyzeBook(1), default), Is.True);
            Assert.That(await handler.Handle(new AnalyzeBook(2), default), Is.False);
            db.ClearChangeTracker();
            var current = await db.CurrentAnalyses().SingleAsync();
            Assert.That(current.Traits().Single().Key, Is.EqualTo("tension"));
            Assert.That(current.StyleGroups, Is.EqualTo(new[] { "fiction" }));
            Assert.That(current.TagKeys, Has.Length.EqualTo(2));
            Assert.That(current.GenreKeys, Is.EqualTo(new[] { "хоррор" }));
            await DbDataCreator.CreateBookAsync(db, "Second", evidence, [], []);
            using var again = OpenAiBookAnalyzerTests.Client(OpenAiBookAnalyzerTests.Reply(
                ReplyWithTopic("ГОРОДСКИЕ   ЛЕГЕНДЫ")));
            var next = new AnalyzeBookHandler(db, new OpenAiBookAnalyzer(again, Config), TimeProvider.System);
            Assert.That(await next.Handle(new AnalyzeBook(2), default), Is.True);
            Assert.That(await db.BookTags.Select(t => t.Name).ToArrayAsync(),
                Is.EquivalentTo(new[] { "Хоррор", "Городские легенды" }));
            var other = await db.CurrentAnalyses().SingleAsync(a => a.BookId != book.Id);
            Assert.That(other.Traits(), Is.Empty);
            Assert.That(other.TagKeys, Is.EqualTo(current.TagKeys));
            Assert.That(other.GenreKeys, Is.EqualTo(current.GenreKeys));
        });
    }

    [Test]
    public async Task BackfillsReadingStyleOnceAlongsideTagsAndClearsItOnMetadataEdits()
    {
        const string evidence = "В книге есть примеры диалогов";
        await WithServicesAsync(async (_, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db, "Спроси маму", evidence);
            var analysis = new BookAnalysis { BookId = book.Id };
            analysis.Complete(book.TimeOfUpdate, [], []);
            db.BookAnalyses.Add(analysis);
            await db.SaveChangesAsync();

            var json = JsonSerializer.Serialize(new
            {
                groups = new[] { "business" },
                traits = Array.Empty<object>(),
                tags = Array.Empty<object>(),
                axes = new[] { new { key = "illustration", score = 4, reason = evidence } },
                formats = new[] { new { key = "dialogues", evidence } }
            });
            using var http = OpenAiBookAnalyzerTests.Client(OpenAiBookAnalyzerTests.Reply(json));
            var handler = new AnalyzeBookHandler(db, new OpenAiBookAnalyzer(http, Config), TimeProvider.System);
            Assert.That(await handler.Handle(new AnalyzeBook(2), default), Is.True);
            Assert.That(await handler.Handle(new AnalyzeBook(2), default), Is.False);
            db.ClearChangeTracker();
            var current = await db.CurrentAnalyses().SingleAsync();
            Assert.That(current.StyleGroups, Is.EqualTo(new[] { "business" }));
            Assert.That(current.StyleScores, Is.EqualTo(new[] { 0, 0, 0, 4, 0 }));
            Assert.That(current.Formats, Is.EqualTo(new[] { "dialogues" }));
            Assert.That((await db.DnaUsage.SingleAsync()).Requests, Is.EqualTo(1));

            (await db.Books.SingleAsync()).Description = "Иная аннотация";
            await db.SaveChangesAsync();
            db.ClearChangeTracker();
            var stale = await db.BookAnalyses.SingleAsync();
            Assert.That(stale.StyleScores, Is.Null);
            Assert.That(stale.StyleGroups, Is.Null);
            Assert.That(stale.Formats, Is.Null);
        });
    }

    [Test]
    public async Task MetadataEditClearsTagsEvenIfAnOlderWorkerRepopulatesOnlyTraits()
    {
        await WithServicesAsync(async (_, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var tag = BookTag.Parse("Хоррор");
            db.BookTags.Add(tag);
            var analysis = new BookAnalysis { BookId = book.Id };
            analysis.Complete(book.TimeOfUpdate, [], [tag.Key], genreKeys: [tag.Key]);
            db.BookAnalyses.Add(analysis);
            await db.SaveChangesAsync();

            book.Description = "Совсем другая тема";
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE book_analyses SET "SourceUpdatedAt" = now() WHERE "BookId" = {book.Id}
                """);
            db.ClearChangeTracker();
            var current = await db.CurrentAnalyses().SingleAsync();
            Assert.That(current.TagKeys, Is.Null);
            Assert.That(current.GenreKeys, Is.Null);
            Assert.That(current.AnalysisVersion, Is.Zero);
        });
    }

    [Test]
    public async Task FailedTagBackfillKeepsCurrentTraitsAndDefersRetry()
    {
        await WithServicesAsync(async (_, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var analysis = new BookAnalysis { BookId = book.Id };
            analysis.Complete(book.TimeOfUpdate, [new DnaTrait("methods", 5, "Методика.")]);
            db.BookAnalyses.Add(analysis);
            await db.SaveChangesAsync();
            using var http = OpenAiBookAnalyzerTests.Client(new HttpResponseMessage(HttpStatusCode.TooManyRequests));
            var handler = new AnalyzeBookHandler(db, new OpenAiBookAnalyzer(http, Config), TimeProvider.System);
            Assert.ThrowsAsync<HttpRequestException>(() => handler.Handle(new AnalyzeBook(2), default));
            db.ClearChangeTracker();
            var current = await db.CurrentAnalyses().SingleAsync();
            Assert.That(current.Traits().Single().Key, Is.EqualTo("methods"));
            Assert.That(current.TagKeys, Is.Null);
            Assert.That(current.RetryAfter, Is.GreaterThan(DateTime.UtcNow));
            Assert.That(await handler.Handle(new AnalyzeBook(2), default), Is.False);
            Assert.That((await db.DnaUsage.SingleAsync()).Requests, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task RefreshesLegacyEightTraitRowsOnceWithinQuota()
    {
        await WithServicesAsync(async (_, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO book_analyses ("BookId", "SourceUpdatedAt", "Scores", "Reasons")
                VALUES ({book.Id}, now(), ARRAY[5,1,1,1,1,1,1,1], array_fill('old'::text, ARRAY[8]))
                """);
            using var http = OpenAiBookAnalyzerTests.Client(
                OpenAiBookAnalyzerTests.Reply(JsonSerializer.Serialize(OpenAiBookAnalyzerTests.UnknownTraits())));
            var handler = new AnalyzeBookHandler(db, new OpenAiBookAnalyzer(http, Config), TimeProvider.System);
            Assert.That(await handler.Handle(new AnalyzeBook(0), default), Is.False);
            Assert.That(await handler.Handle(new AnalyzeBook(1), default), Is.True);
            Assert.That(await handler.Handle(new AnalyzeBook(2), default), Is.False);
            Assert.That((await db.DnaUsage.SingleAsync()).Requests, Is.EqualTo(1));
            Assert.That((await db.BookAnalyses.SingleAsync()).Traits(), Is.Empty);
        });
    }

    [TestCase(OpenLibraryCatalogImporter.MissingDescription)]
    [TestCase(OpenLibraryCatalogImporter.LegacyMissingDescription)]
    [TestCase("   ")]
    public async Task AnalyzesBooksWithoutDescriptionsOnce(string description)
    {
        await WithServicesAsync(async (_, db) =>
        {
            await DbDataCreator.CreateBookAsync(db, "Морской волк", description);
            using var http = OpenAiBookAnalyzerTests.Client(
                OpenAiBookAnalyzerTests.Reply(JsonSerializer.Serialize(OpenAiBookAnalyzerTests.Fiction(1))),
                inspectBody: body => Assert.That(JsonElement.Parse(body.GetProperty("input").GetString())
                    .GetProperty("description").GetString(), Is.Empty));
            var handler = new AnalyzeBookHandler(db, new OpenAiBookAnalyzer(http, Config), TimeProvider.System);
            Assert.That(await handler.Handle(new AnalyzeBook(2), default), Is.True);
            Assert.That(await handler.Handle(new AnalyzeBook(2), default), Is.False);
            var analysis = await db.CurrentAnalyses().SingleAsync();
            Assert.That(analysis.Traits().Single(t => t.Key == "humor").Score, Is.EqualTo(1));
            Assert.That(analysis.TagKeys, Is.Empty);
        });
    }

    [Test]
    public async Task RefreshesPreviousScoresBeforeNewArrivalsWithoutDroppingTags()
    {
        await WithServicesAsync(async (_, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db, "Мартин Иден");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO book_analyses ("BookId", "SourceUpdatedAt", "Scores", "Reasons",
                    "TagKeys", "StyleGroups", "StyleScores", "Formats")
                VALUES ({book.Id}, now(), array_fill(4, ARRAY[8]) || array_fill(0, ARRAY[23]),
                    array_fill('old'::text, ARRAY[31]), ARRAY['классика'], ARRAY['fiction'],
                    array_fill(0, ARRAY[5]), ARRAY[]::text[])
                """);
            Assert.That((await db.CurrentAnalyses().SingleAsync()).Traits(), Has.Length.EqualTo(8));
            await DbDataCreator.CreateBookAsync(db, "Newer", authorIds: [], categoryIds: []);
            using var http = OpenAiBookAnalyzerTests.Client(
                OpenAiBookAnalyzerTests.Reply(JsonSerializer.Serialize(OpenAiBookAnalyzerTests.Fiction(2))));
            var handler = new AnalyzeBookHandler(db, new OpenAiBookAnalyzer(http, Config), TimeProvider.System);
            Assert.That(await handler.Handle(new AnalyzeBook(2), default), Is.True);
            db.ClearChangeTracker();
            var current = await db.CurrentAnalyses().SingleAsync();
            Assert.That(current.BookId, Is.EqualTo(book.Id));
            Assert.That(current.AnalysisVersion, Is.EqualTo(BookAnalysis.CurrentVersion));
            Assert.That(current.Traits().Select(t => t.Score), Is.EqualTo(new[] { 5, 4, 2 }));
            Assert.That(current.TagKeys, Is.EqualTo(new[] { "классика" }));
        });
    }

    [Test]
    public async Task ReservesOneRequestAcrossWorkersAndRefreshesOnlyChangedMetadata()
    {
        await WithServicesAsync(async (_, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db, "Rated", authorIds: [], categoryIds: []);
            db.BookOpinions.Add(new BookOpinion(5, "Private review", _currentUser.Id, book.Id));
            await db.SaveChangesAsync();
        });

        var calls = 0;
        Task Run(int limit) => WithServicesAsync(async (_, db) =>
        {
            using var http = OpenAiBookAnalyzerTests.Client(
                OpenAiBookAnalyzerTests.Reply(JsonSerializer.Serialize(OpenAiBookAnalyzerTests.UnknownTraits())),
                _ => Interlocked.Increment(ref calls),
                body => Assert.That(body.ToString(), Does.Not.Contain("Private review").And.Contain("Rated")));
            var handler = new AnalyzeBookHandler(db, new OpenAiBookAnalyzer(http, Config), TimeProvider.System);
            await handler.Handle(new AnalyzeBook(limit), default);
        });

        await Task.WhenAll(Run(1), Run(1));
        await Run(2);
        Assert.That(calls, Is.EqualTo(1));
        await WithServicesAsync(async (_, db) =>
        {
            Assert.That((await db.BookAnalyses.SingleAsync()).Traits(), Is.Empty);
            var book = await db.Books.SingleAsync(b => b.Title == "Rated");
            book.ImageData = [1, 2, 3];
            book.Isbn = "9780141036144";
            await db.SaveChangesAsync();
        });
        await Run(2);
        Assert.That(calls, Is.EqualTo(1));
        await WithServicesAsync(async (_, db) =>
        {
            var book = await db.Books.SingleAsync(b => b.Title == "Rated");
            var category = await DbDataCreator.CreateCategoryAsync(db, "Updated");
            db.Entry(new BookCategory(category) { BookId = book.Id }).State = EntityState.Added;
            await db.SaveChangesAsync();
        });
        await Run(1);
        Assert.That(calls, Is.EqualTo(1));
        await Run(2);
        Assert.That(calls, Is.EqualTo(2));
        await WithServicesAsync(async (_, db) =>
        {
            var book = await db.Books.SingleAsync(b => b.Title == "Rated");
            book.Description = "New description";
            await db.SaveChangesAsync();
        });
        await Run(3);
        Assert.That(calls, Is.EqualTo(3));
    }

    [Test]
    public async Task FailedAnalysisSpendsQuotaAndDefersRetryWithoutBlockingOtherBooks()
    {
        await WithServicesAsync(async (_, db) =>
        {
            await DbDataCreator.CreateBookAsync(db, "New");
            var rated = await DbDataCreator.CreateBookAsync(db, "Rated", authorIds: [], categoryIds: []);
            db.BookOpinions.Add(new BookOpinion(5, "Loved it", _currentUser.Id, rated.Id));
            await db.SaveChangesAsync();
            using var http = OpenAiBookAnalyzerTests.Client(new HttpResponseMessage(HttpStatusCode.TooManyRequests));
            var handler = new AnalyzeBookHandler(db, new OpenAiBookAnalyzer(http, Config), TimeProvider.System);
            Assert.ThrowsAsync<HttpRequestException>(() => handler.Handle(new AnalyzeBook(2), default));
            var analysis = await db.BookAnalyses.SingleAsync();
            Assert.That(analysis.BookId, Is.EqualTo(rated.Id));
            Assert.That(analysis.SourceUpdatedAt, Is.Null);
            Assert.That(analysis.RetryAfter, Is.GreaterThan(DateTime.UtcNow));
            Assert.That((await db.DnaUsage.SingleAsync()).Requests, Is.EqualTo(1));
        });
        await WithServicesAsync(async (_, db) =>
        {
            using var http = OpenAiBookAnalyzerTests.Client(
                OpenAiBookAnalyzerTests.Reply(JsonSerializer.Serialize(OpenAiBookAnalyzerTests.UnknownTraits())));
            var handler = new AnalyzeBookHandler(db, new OpenAiBookAnalyzer(http, Config), TimeProvider.System);
            Assert.That(await handler.Handle(new AnalyzeBook(2), default), Is.True);
            Assert.That(await db.BookAnalyses.CountAsync(a => a.SourceUpdatedAt != null), Is.EqualTo(1));
        });
    }
}
