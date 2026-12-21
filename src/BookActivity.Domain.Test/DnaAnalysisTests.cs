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

    [Test]
    public async Task ReservesOneRequestAcrossWorkersAndRefreshesOnlyChangedMetadata()
    {
        await WithServicesAsync(async (_, db) =>
        {
            await DbDataCreator.CreateBookAsync(db, "No text", OpenLibraryCatalogImporter.MissingDescription);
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
