using System.Net;
using System.Net.Http.Json;
using BookActivity.Api;
using BookActivity.Common.Test;
using BookActivity.Infrastructure.Data.EF;
using Hangfire;
using Hangfire.Storage;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Moq.Protected;
using Path = System.IO.Path;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    private const string CoverIsbn = "9785386094362";

    [TestCase("", "900")]
    [TestCase("test", "0")]
    [TestCase("test", "invalid")]
    public async Task DisabledGoogleCoversLeaveHangfireOff(string key, string limit)
    {
        await WithApi((_, services) =>
        {
            Assert.That(services.GetService<JobStorage>(), Is.Null);
            return Task.CompletedTask;
        }, host => host.ConfigureAppConfiguration(config => config.AddInMemoryCollection(
            new Dictionary<string, string>
            {
                ["GoogleBooks:ApiKey"] = key,
                ["GoogleBooks:DailyLimit"] = limit,
                ["OpenLibrary:Enabled"] = "false"
            })));
    }

    [Test]
    public async Task GoogleCoversOnlyEnrichPlaceholdersAndRespectQuotaAndManualReplacement()
    {
        var requests = 0;
        var placeholder = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Images",
            "catalog-placeholder.png"));
        await WithCoverJob(async services =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
            var book = await DbDataCreator.CreateBookAsync(db, "Empty", imageData: placeholder);
            book.Isbn = "978-5-386-09436-2";
            var local = await DbDataCreator.CreateBookAsync(db, "Local", "Text", [], [], [1, 2]);
            local.Isbn = "9780747532699";
            var remote = await DbDataCreator.CreateBookAsync(db, "Remote", "Text", [], [], placeholder);
            remote.OpenLibraryCoverId = 12;
            remote.Isbn = "9780140328721";
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var worker = scope.ServiceProvider.GetRequiredService<GoogleCoverWorker>();
            await worker.ExecuteAsync(default);
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            var result = await executor.ExecuteAsync($$"""
                { books(take: 5) { items { coverUrl } } bookDetails(bookId: "{{book.Id}}") { coverUrl } }
                """);
            Assert.That(result.ToJson(), Does.Not.Contain("errors"));
            Assert.That(result.ToJson().Split("googleBooks=" + CoverIsbn), Has.Length.EqualTo(3));

            var stored = await db.Books.SingleAsync(b => b.Id == book.Id);
            Assert.That(stored.ImageData, Is.EqualTo(placeholder));
            stored.ImageData = [4, 5, 6];
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            Assert.That((await db.Books.SingleAsync(b => b.Id == book.Id)).GoogleCoverIsbn, Is.Null);
            var extra = await DbDataCreator.CreateBookAsync(db, "Later", "Text", [], [], placeholder);
            extra.Isbn = CoverIsbn;
            await db.SaveChangesAsync();
            await worker.ExecuteAsync(default);
            Assert.That(requests, Is.EqualTo(2));
        }, request =>
        {
            requests++;
            if (request.RequestUri.Host == "www.googleapis.com")
            {
                Assert.That(request.RequestUri.Query, Does.Contain("isbn:" + CoverIsbn).And.Not.Contain("secret"));
                Assert.That(request.Headers.GetValues("X-Goog-Api-Key").Single(), Is.EqualTo("secret"));
                return CoverReply(CoverIsbn);
            }

            Assert.That(request.RequestUri.Host, Is.EqualTo("books.google.com"));
            Assert.That(request.RequestUri.Query, Does.Contain("vid=ISBN" + CoverIsbn));
            Assert.That(request.Headers.Contains("X-Goog-Api-Key"), Is.False);
            return new HttpResponseMessage { Content = new ByteArrayContent(placeholder) };
        }, "1");
    }

    [TestCase("mismatch")]
    [TestCase("missing")]
    [TestCase("invalid")]
    [TestCase("placeholder")]
    [TestCase("forbiddenImage")]
    [TestCase("removed")]
    [TestCase("quota")]
    public async Task GoogleCoversSkipBadResultsAndBackOff(string scenario)
    {
        var requests = 0;
        await WithCoverJob(async services =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
            var placeholder = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Images",
                "catalog-placeholder.png"));
            var book = await DbDataCreator.CreateBookAsync(db, imageData: placeholder);
            book.Isbn = CoverIsbn;
            if (scenario == "removed")
            {
                await db.SaveChangesAsync();
                book.GoogleCoverIsbn = CoverIsbn;
                book.GoogleCoverRetryAt = DateTime.UtcNow.AddDays(-1);
            }

            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var worker = scope.ServiceProvider.GetRequiredService<GoogleCoverWorker>();
            await worker.ExecuteAsync(default);
            if (scenario == "quota")
            {
                using var connection = services.GetRequiredService<JobStorage>().GetConnection();
                var until = connection.GetAllEntriesFromHash("google-books:usage")["pauseUntil"];
                Assert.That(long.Parse(until), Is.GreaterThan(DateTime.UtcNow.AddHours(2).Ticks));
                var other = await DbDataCreator.CreateBookAsync(db, "Second", "Text", [], [], placeholder);
                other.Isbn = "9780747532699";
                await db.SaveChangesAsync();
            }

            await worker.ExecuteAsync(default);
            Assert.That(requests, Is.EqualTo(scenario is "invalid" or "placeholder" or "forbiddenImage" ? 2 : 1));
            Assert.That(await db.Books.AnyAsync(b => b.GoogleCoverIsbn != null), Is.False);
            if (scenario != "quota")
            {
                var retry = await db.Books.Select(b => b.GoogleCoverRetryAt).SingleAsync();
                Assert.That(retry, Is.GreaterThan(DateTime.UtcNow.AddDays(29)));
            }
        }, request =>
        {
            requests++;
            if (scenario == "placeholder" && request.RequestUri.Host == "books.google.com")
            {
                var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Images",
                    "catalog-placeholder.png"));
                return new HttpResponseMessage
                {
                    Headers = { CacheControl = new() { MaxAge = TimeSpan.FromSeconds(30) } },
                    Content = new ByteArrayContent(bytes)
                };
            }

            return scenario switch
            {
                "quota" => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                {
                    Headers = { RetryAfter = new(TimeSpan.FromHours(3)) }
                },
                "forbiddenImage" when request.RequestUri.Host == "books.google.com" =>
                    new HttpResponseMessage(HttpStatusCode.Forbidden),
                "mismatch" => CoverReply("9780747532699"),
                "missing" or "removed" => new HttpResponseMessage
                {
                    Content = JsonContent.Create(new { totalItems = 0 })
                },
                _ => request.RequestUri.Host == "www.googleapis.com" ? CoverReply(CoverIsbn)
                    : new HttpResponseMessage { Content = new StringContent("<html>error</html>") }
            };
        });
    }

    private static HttpResponseMessage CoverReply(string isbn) => new()
    {
        Content = JsonContent.Create(new
        {
            items = new[]
            {
                new
                {
                    volumeInfo = new
                    {
                        industryIdentifiers = new[] { new { type = "ISBN_13", identifier = isbn } },
                        imageLinks = new { thumbnail = "http://books.google.com/books/content?id=example" }
                    }
                }
            }
        })
    };

    private Task WithCoverJob(Func<IServiceProvider, Task> action,
        Func<HttpRequestMessage, HttpResponseMessage> respond, string limit = "10")
    {
        var handler = new Mock<HttpMessageHandler>();
        handler.Protected().Setup<Task<HttpResponseMessage>>("SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .Returns((HttpRequestMessage request, CancellationToken _) => Task.FromResult(respond(request)));
        return WithApi((_, services) =>
        {
            using var connection = services.GetRequiredService<JobStorage>().GetConnection();
            var job = connection.GetRecurringJobs().Single();
            Assert.That(job.Id, Is.EqualTo("google-books-covers"));
            Assert.That(job.Cron, Is.EqualTo(Cron.Minutely()));
            services.GetRequiredService<IRecurringJobManager>().RemoveIfExists(job.Id);
            return action(services);
        }, host => host.ConfigureAppConfiguration(config =>
            config.AddInMemoryCollection(new Dictionary<string, string>
            {
                ["GoogleBooks:ApiKey"] = "secret",
                ["GoogleBooks:DailyLimit"] = limit,
                ["OpenLibrary:Enabled"] = "false"
            })).ConfigureServices(services => services.AddHttpClient(nameof(GoogleCoverWorker))
                .ConfigurePrimaryHttpMessageHandler(() => handler.Object)));
    }
}
