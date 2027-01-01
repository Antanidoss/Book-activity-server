using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BookActivity.Api;
using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Initialization;
using Hangfire;
using Hangfire.Storage;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace BookActivity.Domain.Test;

public class OpenLibraryWorkerTests : BaseTest
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task AfterDumpResumesAfterQuotaEvenIfAConsumedEditionDisappears(bool sameTimestamp)
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            var since = new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc);
            db.OpenLibraryImportStates.Add(new()
            {
                Id = 1,
                LastSuccess = DateTime.UnixEpoch,
                DiscoverySince = since
            });
            await db.SaveChangesAsync();

            var editions = new[]
            {
                RecentEdition(3, "English", "eng", since.AddDays(3)),
                RecentEdition(2, "Новинка", "rus", sameTimestamp ? since : since.AddDays(2)),
                RecentEdition(1, "На границе", "rus", since)
            };
            var windows = new List<string>();
            var api = new SearchHandler((query, _) =>
            {
                Assert.That(query, Does.Contain("edition_key:"));
                return Page([], 0, 0);
            }, json =>
            {
                var query = JsonSerializer.Deserialize<JsonElement>(json);
                switch (query.GetProperty("type").GetString())
                {
                    case "/type/edition":
                        Assert.That(query.GetProperty("sort").GetString(), Is.EqualTo("-created"));
                        Assert.That(query.GetProperty("languages").GetString(), Is.EqualTo("/languages/rus"));
                        windows.Add(query.GetProperty("created<").GetString());
                        Assert.That(query.GetProperty("created>").GetString(), Does.StartWith("2026-11-29"));
                        // Open Library removed the first row while we waited for the next quota.
                        var visible = windows.Count == 1 ? editions : editions[(sameTimestamp ? 1 : 2)..];
                        var offset = query.GetProperty("offset").GetInt32();
                        return JsonContentResponse(JsonSerializer.Serialize(visible.Skip(offset)));
                    case "/type/work":
                        return JsonContentResponse("""
                            [
                              {"key":"/works/OL1W","authors":[{"author":{"key":"/authors/OL1A"}}]},
                              {"key":"/works/OL2W","authors":[{"author":{"key":"/authors/OL1A"}}],
                               "description":{"value":"Русская аннотация"},"subjects":["Mystery fiction"]}
                            ]
                            """);
                    case "/type/author":
                        return JsonContentResponse("""[{"key":"/authors/OL1A","name":"Иван Петров"}]""");
                    default:
                        throw new InvalidOperationException(json);
                }
            });
            var worker = Worker(services, api);
            await worker.RunAsync(default);

            var state = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync();
            Assert.That(state.SearchOffset, Is.EqualTo(2));
            Assert.That(state.DiscoverySince, Is.EqualTo(since));
            Assert.That(state.DiscoveryHead, Is.GreaterThan(since));
            var book = await db.Books.SingleAsync();
            Assert.That(book.Title, Is.EqualTo("Новинка"));
            Assert.That(book.Description, Is.EqualTo("Русская аннотация"));
            Assert.That(book.OpenLibraryCoverId, Is.EqualTo(42));
            Assert.That(book.Isbn, Is.EqualTo("9780306406157"));

            await worker.RunAsync(default, "resume");
            Assert.That(windows, Has.Count.EqualTo(2));
            Assert.That(windows[1], Is.EqualTo("2026-11-30T00:00:00.000001"));
            Assert.That(await db.Books.Select(b => b.Title).ToListAsync(),
                Is.EquivalentTo(new[] { "На границе", "Новинка" }));
            var completed = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync();
            Assert.That(completed.SearchOffset, Is.Zero);
            Assert.That(completed.DiscoverySince, Is.EqualTo(state.DiscoveryHead));
            Assert.That(completed.DiscoveryHead, Is.Null);
            Assert.That(completed.LastSuccess, Is.EqualTo(state.LastSuccess));
        });
    }

    private static object RecentEdition(int id, string title, string language, DateTime created) => new
    {
        key = $"/books/OL{id}M",
        title,
        languages = new[] { new { key = "/languages/" + language } },
        works = new[] { new { key = $"/works/OL{id}W" } },
        created = new
        {
            value = created.ToString("yyyy-MM-ddTHH:mm:ss.ffffff")
        },
        covers = new[] { -1, 42 },
        isbn_13 = new[] { "9780306406157" },
        description = "English description"
    };

    [Test]
    public async Task ArrivalsResumeTheSamePeriodAfterFailureAndStartNextPeriodAtThePreviousEnd()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            var since = DateTime.UtcNow.Date.AddDays(-2);
            db.OpenLibraryImportStates.Add(new()
            {
                Id = 1,
                LastSuccess = DateTime.UnixEpoch,
                DiscoverySince = since
            });
            await db.SaveChangesAsync();

            var calls = new List<JsonElement>();
            var api = new SearchHandler((_, _) => throw new InvalidOperationException(), json =>
            {
                calls.Add(JsonSerializer.Deserialize<JsonElement>(json));
                if (calls.Count == 1)
                {
                    var filtered = Enumerable.Range(1, 100)
                        .Select(id => RecentEdition(id, "Latin", "rus", since.AddMinutes(100 - id)));
                    return JsonContentResponse(JsonSerializer.Serialize(filtered));
                }

                return calls.Count == 2
                    ? new HttpResponseMessage(HttpStatusCode.BadGateway)
                    : JsonContentResponse("[]");
            });

            var worker = Worker(services, api);
            Assert.ThrowsAsync<HttpRequestException>(() => worker.RunAsync(default));
            var state = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync();
            Assert.That(state.SearchOffset, Is.EqualTo(100));
            Assert.That(state.DiscoverySince, Is.EqualTo(since));
            Assert.That(state.DiscoveryHead, Is.Not.Null);

            await worker.RunAsync(default);
            await worker.RunAsync(default, "next-period");
            Assert.That(calls.Select(q => q.GetProperty("offset").GetInt32()), Is.All.Zero);
            Assert.That(calls[1].GetProperty("created<").GetDateTime(), Is.EqualTo(since.AddMicroseconds(1)));
            Assert.That(calls[2].GetProperty("created<").GetDateTime(), Is.EqualTo(since.AddMicroseconds(1)));
            Assert.That(calls[3].GetProperty("created>").GetDateTime(),
                Is.EqualTo(state.DiscoveryHead.Value.AddMicroseconds(-1)));
            Assert.That(await db.Books.AnyAsync(), Is.False);
        });
    }

    [Test]
    public async Task EntirePageWithSameCreationTimeReadsTheRestOfThatGroup()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            var since = DateTime.UtcNow.Date.AddDays(-1);
            db.OpenLibraryImportStates.Add(new()
            {
                Id = 1,
                LastSuccess = DateTime.UnixEpoch,
                DiscoverySince = since
            });
            await db.SaveChangesAsync();

            var calls = 0;
            var api = new SearchHandler((_, _) => throw new InvalidOperationException(), json =>
            {
                var query = JsonSerializer.Deserialize<JsonElement>(json);
                Assert.That(query.GetProperty("offset").GetInt32(), Is.EqualTo(calls * 100));
                calls++;
                var filtered = Enumerable.Range(1, calls == 1 ? 100 : 1)
                    .Select(id => RecentEdition(id + 100 * calls, "Latin", "rus", since));
                return JsonContentResponse(JsonSerializer.Serialize(filtered));
            });

            await Worker(services, api).RunAsync(default);
            Assert.That(calls, Is.EqualTo(2));
            var state = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync();
            Assert.That(state.DiscoverySince, Is.GreaterThan(since));
            Assert.That(state.SearchOffset, Is.Zero);
        });
    }

    [Test]
    public async Task InvalidDiscoveryResponseKeepsTheLastCommittedWindow()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            var since = DateTime.UtcNow.Date.AddDays(-2);
            db.OpenLibraryImportStates.Add(new()
            {
                Id = 1,
                LastSuccess = DateTime.UnixEpoch,
                DiscoverySince = since
            });
            await db.SaveChangesAsync();
            var api = new SearchHandler((_, _) => throw new InvalidOperationException(),
                _ => JsonContentResponse("""[{"key":"/books/OL1M"}]"""));
            Assert.ThrowsAsync<InvalidDataException>(() => Worker(services, api).RunAsync(default));
            var state = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync();
            Assert.That(state.DiscoverySince, Is.EqualTo(since));
            Assert.That(state.LastSuccess, Is.EqualTo(DateTime.UnixEpoch));
            Assert.That(state.SearchOffset, Is.Zero);
        });
    }

    [Test]
    public async Task BackfillReschedulesWithSameCutoffWhenOpenLibraryRequestsADelay()
    {
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            db.Authors.Add(new Author("Jane", "Austen")
            {
                OpenLibraryAuthorKey = "/authors/OL1A"
            });
            await db.SaveChangesAsync();
            var before = DateTime.UtcNow;
            var api = new SearchHandler((_, _) => throw new InvalidOperationException(),
                _ => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                {
                    Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromHours(2)) }
                });
            var connection = Mock.Of<IStorageConnection>();
            var storage = Mock.Of<JobStorage>(s => s.GetConnection() == connection);
            var jobs = new Mock<IBackgroundJobClient>();
            var worker = new AuthorNameBackfill(db, api, new ConfigurationBuilder().Build(), storage,
                jobs.Object, NullLogger<AuthorNameBackfill>.Instance, new AttemptClock());

            await worker.ExecuteAsync(before, default);

            jobs.Verify(j => j.Create(It.Is<Hangfire.Common.Job>(job => (DateTime)job.Args[0] == before),
                It.Is<Hangfire.States.IState>(state =>
                    ((Hangfire.States.ScheduledState)state).EnqueueAt >= before.AddHours(2))), Times.Once);
        });
    }

    [Test]
    public async Task BackfillChecksTitlesSkipsAmbiguityAndResumesAfterFailureOnlyOnce()
    {
        await WithServicesAsync(async (_, database) =>
        {
            var db = (BookActivityContext)database;
            var linked = new Author("Jane", "Austen") { OpenLibraryAuthorKey = "/authors/OL1A" };
            var edited = new Author("Janet", "Austen") { OpenLibraryAuthorKey = "/authors/OL2A" };
            var unlinked = new Author("Jack", "London");
            var ambiguous = new Author("John", "Smith");
            var changed = new Author("Mark", "Twain");
            db.Books.Add(new Book("Tom Sawyer", "", [1], [new BookAuthor(changed)]));
            db.Authors.AddRange(linked, edited, new Author("Иван", "Иванов"));
            db.Books.Add(new Book("The Sea-Wolf", "", [1], [new BookAuthor(unlinked)]));
            db.Books.Add(new Book("Stories", "", [1], [new BookAuthor(ambiguous)]));
            await db.SaveChangesAsync();
            var before = DateTime.UtcNow;
            db.Authors.Add(new Author("Later", "Writer") { OpenLibraryAuthorKey = "/authors/OL9A" });
            await db.SaveChangesAsync();

            var progress = new Dictionary<string, string>();
            var connection = new Mock<IStorageConnection>();
            connection.Setup(c => c.GetAllEntriesFromHash("author-names-ru-v1")).Returns(progress);
            connection.Setup(c => c.SetRangeInHash("author-names-ru-v1",
                    It.IsAny<IEnumerable<KeyValuePair<string, string>>>()))
                .Callback<string, IEnumerable<KeyValuePair<string, string>>>((_, entries) =>
                {
                    foreach (var entry in entries)
                    {
                        progress[entry.Key] = entry.Value;
                    }
                });
            var storage = Mock.Of<JobStorage>(s => s.GetConnection() == connection.Object);
            var attempts = 0;
            var api = new SearchHandler((query, _) => query.Contains("Tom Sawyer")
                ? JsonContentResponse("""
                    {"start":0,"numFound":1,"docs":[
                      {"title":"Tom Sawyer","author_key":["OL7A"],"author_name":["Mark Twain"]}]}
                    """)
                : query.Contains("The Sea-Wolf")
                ? JsonContentResponse("""
                    {"start":0,"numFound":2,"docs":[
                      {"title":"The Sea-Wolf","author_key":["OL3A"],"author_name":["Jack London"]},
                      {"title":"Another book","author_key":["OL4A"],"author_name":["Jack London"]}]}
                    """)
                : JsonContentResponse("""
                    {"start":0,"numFound":2,"docs":[
                      {"title":"Stories","author_key":["OL5A"],"author_name":["John Smith"]},
                      {"title":"Stories","author_key":["OL6A"],"author_name":["John Smith"]}]}
                    """),
                query =>
                {
                    Assert.That(query, Does.Not.Contain("OL9A").And.Not.Contain("OL5A").And.Not.Contain("OL6A"));
                    if (attempts == 1)
                    {
                        db.Books.Where(b => b.Title == "Tom Sawyer").ExecuteUpdate(s => s.SetProperty(
                            b => b.Title, "A different book"));
                    }

                    return JsonContentResponse("""
                        [{"key":"/authors/OL1A","name":"Jane Austen","remote_ids":{"wikidata":"Q1"}},
                         {"key":"/authors/OL2A","name":"Jane Austen","remote_ids":{"wikidata":"Q2"}},
                         {"key":"/authors/OL3A","name":"Jack London","remote_ids":{"wikidata":"Q3"}},
                         {"key":"/authors/OL7A","name":"Mark Twain","remote_ids":{"wikidata":"Q7"}}]
                        """);
                },
                wikidata: _ => ++attempts == 1 ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                    : JsonContentResponse("""
                        {"entities":{"Q1":{"labels":{"ru":{"value":"Джейн Остин"}}},
                                     "Q2":{"labels":{"ru":{"value":"Другая Остин"}}},
                                     "Q3":{"labels":{"ru":{"value":"Джек Лондон"}}},
                                     "Q7":{"labels":{"ru":{"value":"Марк Твен"}}}}}
                        """));
            var worker = new AuthorNameBackfill(db, api, new ConfigurationBuilder().Build(), storage,
                Mock.Of<IBackgroundJobClient>(),
                NullLogger<AuthorNameBackfill>.Instance, new AttemptClock());

            Assert.ThrowsAsync<HttpRequestException>(() => worker.ExecuteAsync(before, default));
            Assert.That(progress.ContainsKey("cursor"), Is.False);
            await worker.ExecuteAsync(before, default);
            await worker.ExecuteAsync(before, default);

            Assert.That(attempts, Is.EqualTo(2));
            Assert.That(api.Requests, Is.EqualTo(6));
            db.ChangeTracker.Clear();
            Assert.That(await db.Authors.Where(a => a.Id == linked.Id).Select(a => a.Surname).SingleAsync(),
                Is.EqualTo("Остин"));
            Assert.That(await db.Authors.CountAsync(a => a.OriginalName != null), Is.EqualTo(2));
            var saved = await db.Books.Where(b => b.Title == "The Sea-Wolf")
                .SelectMany(b => b.BookAuthors).Select(a => a.Author).SingleAsync();
            Assert.That(saved.Id, Is.EqualTo(unlinked.Id));
            Assert.That(saved.Surname, Is.EqualTo("Лондон"));
            Assert.That(saved.OriginalName, Is.EqualTo("Jack London"));
        });
    }

    [Test]
    public async Task UsesRussianLabelsByAuthorKeyForNewAndExistingBooksAndKeepsOriginalSearch()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            var existing = OpenLibraryImportTests.Document(1, "Первая") with
            {
                AuthorKeys = ["OL1A", "OL2A"],
                AuthorNames = ["Jane Austen", "Lev Tolstoy"]
            };
            var incoming = OpenLibraryImportTests.Document(2, "Вторая") with
            {
                AuthorKeys = ["OL3A", "OL4A", "OL5A", "OL6A"],
                AuthorNames = ["J. K. Rowling", "Unknown Author", "Иван Иванов", "Another Writer"]
            };
            await OpenLibraryCatalogImporter.ImportPageAsync(db, [existing.ToBook()], [1], 1, default);
            await db.SaveChangesAsync();
            var edited = await db.Authors.SingleAsync(a => a.FirstName == "Jane");
            edited.FirstName = "Janet";
            await db.SaveChangesAsync();
            var api = new SearchHandler((query, offset) =>
                Page([query.Contains("OL1M") ? existing : incoming], offset, 1),
                query => JsonContentResponse(query.Contains("/type/author")
                    ? """
                      [{"key":"/authors/OL3A","remote_ids":{"wikidata":"Q3"}},
                       {"key":"/authors/OL1A","remote_ids":{"wikidata":"Q1"}},
                       {"key":"/authors/OL2A","remote_ids":{"wikidata":"Q2"}},
                       {"key":"/authors/OL6A","remote_ids":{"wikidata":"Q6"}}]
                      """
                    : "[]"),
                wikidata: uri =>
                {
                    var ids = QueryHelpers.ParseQuery(uri.Query)["ids"].ToString().Split('|');
                    Assert.That(ids, Is.EquivalentTo(new[] { "Q1", "Q2", "Q3", "Q6" }));
                    return JsonContentResponse("""
                        {"entities":{"Q1":{"labels":{"ru":{"value":"Джейн Остин"}}},
                                     "Q2":{"labels":{"ru":{"value":"Толстой, Лев Николаевич"}}},
                                     "Q3":{"labels":{"ru":{"value":"Джоан Роулинг"}}},
                                     "Q6":{"labels":{"ru":{"value":"Неверное имя (писатель)"}}}}}
                        """);
                });

            await Worker(services, api).RunAsync(default);

            db.ChangeTracker.Clear();
            var authors = await db.Authors.OrderBy(a => a.OpenLibraryAuthorKey)
                .Select(a => a.FirstName + " " + a.Surname).ToArrayAsync();
            Assert.That(authors, Is.EqualTo(new[]
            {
                "Janet Austen", "Лев Николаевич Толстой", "Джоан Роулинг", "Unknown Author", "Иван Иванов", "Another Writer"
            }));
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            foreach (var term in new[] { "rowling", "РОУЛИНГ", "Lev Tolstoy", "Толстой" })
            {
                var result = await executor.ExecuteAsync($$"""{ books(search: "{{term}}") { totalCount } }""");
                using var json = JsonDocument.Parse(result.ToJson());
                var books = json.RootElement.GetProperty("data").GetProperty("books");
                Assert.That(books.GetProperty("totalCount").GetInt32(), Is.EqualTo(1), term);
            }
        });
    }

    [Test]
    public async Task BrokenSecondBatchKeepsEarlierNamesWithoutDuplicatingLocalAuthorNames()
    {
        await WithServicesAsync(async (services, db) =>
        {
            db.Authors.Add(new Author("Джейн", "Остин"));
            await db.SaveChangesAsync();
            var ids = Enumerable.Range(1, 51);
            var document = OpenLibraryImportTests.Document(1, "Сборник") with
            {
                AuthorKeys = ids.Select(i => $"OL{i}A").ToArray(),
                AuthorNames = ["Jane Austen", "Mark Twain", .. ids.Skip(2).Select(i => $"Author {i}")]
            };
            var calls = 0;
            var api = new SearchHandler((_, _) => Page([document], 0, 1),
                query => JsonContentResponse(query.Contains("/type/author")
                    ? """
                      [{"key":"/authors/OL1A","remote_ids":{"wikidata":"Q1"}},
                       {"key":"/authors/OL2A","remote_ids":{"wikidata":"Q2"}},
                       {"key":"/authors/OL51A","remote_ids":{"wikidata":"Q51"}}]
                      """
                    : "[]"),
                wikidata: _ => ++calls == 1
                    ? JsonContentResponse("""
                        {"entities":{"Q1":{"labels":{"ru":{"value":"Джейн Остин"}}},
                                     "Q2":{"labels":{"ru":{"value":"Марк Твен"}}}}}
                        """)
                    : throw new IOException("Response stream closed"));

            await Worker(services, api).RunAsync(default);

            Assert.That(calls, Is.EqualTo(2));
            Assert.That(await db.Authors.CountAsync(a => a.Surname == "Остин"), Is.EqualTo(1));
            Assert.That(await db.Authors.AnyAsync(a => a.Surname == "Austen"), Is.True);
            Assert.That(await db.Authors.AnyAsync(a => a.Surname == "Твен"), Is.True);
        });
    }

    [TestCase(HttpStatusCode.ServiceUnavailable)]
    [TestCase(HttpStatusCode.OK)]
    public async Task ImportsOriginalNameWhenWikidataIsUnavailable(HttpStatusCode status)
    {
        await WithServicesAsync(async (services, database) =>
        {
            var document = OpenLibraryImportTests.Document(1, "Книга") with
            {
                AuthorKeys = ["OL1A"],
                AuthorNames = ["Jane Austen"]
            };
            var api = new SearchHandler((_, _) => Page([document], 0, 1),
                query => JsonContentResponse(query.Contains("/type/author")
                    ? """[{"key":"/authors/OL1A","remote_ids":{"wikidata":"Q1"}}]"""
                    : "[]"),
                wikidata: _ => status == HttpStatusCode.OK
                    ? JsonContentResponse("invalid json")
                    : new HttpResponseMessage(status));

            await Worker(services, api).RunAsync(default);

            Assert.That(await database.Authors.Select(a => a.Surname).SingleAsync(), Is.EqualTo("Austen"));
        });
    }

    private static HttpResponseMessage JsonContentResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        };

    [Test]
    public async Task DailyImportAlsoBackfillsMissingDescriptionsOutsideTheRegularRefreshBatch()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            var books = Enumerable.Range(1, 51)
                .Select(id => OpenLibraryImportTests.Document(id, $"Книга {id}").ToBook()).ToArray();
            await OpenLibraryCatalogImporter.ImportPageAsync(db, books, [1], books.Length, default);
            await db.SaveChangesAsync();
            var twoDaysAgo = DateTime.UtcNow.AddDays(-2);
            await db.OpenLibraryRecords.ExecuteUpdateAsync(set => set.SetProperty(r => r.LastCheckedAt,
                r => r.WorkKey == "/works/OL1W" ? twoDaysAgo : twoDaysAgo.AddDays(-1)));
            var api = new SearchHandler((query, _) => query.Contains("OL1M")
                ? Page([OpenLibraryImportTests.Document(1, "Книга 1")], 0, 1)
                : Page([], 0, 0));

            await Worker(services, api, provider: "MyMemory").RunAsync(default);

            var book = await db.Books.AsNoTracking().SingleAsync(b => b.Title == "Книга 1");
            Assert.That(book.Description, Is.EqualTo("Аннотация"));
        });
    }

    [Test, Category("ImportReaderAudit")]
    public async Task DuplicateSearchResultDoesNotBlockMissingDescriptionBackfill()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            var one = OpenLibraryImportTests.Document(1, "Первая");
            var two = OpenLibraryImportTests.Document(2, "Вторая");
            var three = OpenLibraryImportTests.Document(3, "Третья");
            var refreshing = false;
            var api = new SearchHandler((_, offset) => refreshing
                    ? Page([one, one, three], offset, 3)
                    : Page([one, two, three], offset, 3),
                _ => new(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(refreshing
                        ? new[] { new { key = "/works/OL1W", description = "Первая аннотация." },
                            new { key = "/works/OL3W", description = "Третья аннотация." } }
                        : [])
                });
            var worker = Worker(services, api, limit: 3, provider: "MyMemory");
            await worker.RunAsync(default);
            Assert.That(await db.Books.CountAsync(b => b.Description == OpenLibraryCatalogImporter.MissingDescription), Is.EqualTo(3));
            await db.OpenLibraryRecords.ExecuteUpdateAsync(set =>
                set.SetProperty(record => record.LastCheckedAt, DateTime.UtcNow.AddDays(-2)));
            refreshing = true;
            await worker.RunAsync(default);
            Assert.That(await db.Books.Where(b => b.Title == "Третья").Select(b => b.Description).SingleAsync(),
                Is.EqualTo("Третья аннотация."));
            Assert.That(await db.Books.CountAsync(), Is.EqualTo(3));
        });
    }

    [Test, Category("FeedTranslationAudit")]
    public async Task TranslationPreservesConfiguredContactAlongsideLanguageAndText()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            const string original = "A café by the sea: sand + water & sun.";
            const string translation = "Книга о море.";
            const string contact = "catalog@example.test";
            Uri translationRequest = null;
            var api = new SearchHandler((_, offset) => Page([OpenLibraryImportTests.Document(1, "Море")], offset, 1),
                _ => new(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new[] { new { key = "/works/OL1W", description = original } })
                },
                request =>
                {
                    translationRequest = request.RequestUri;
                    var query = QueryHelpers.ParseQuery(translationRequest.Query);
                    if (query["de"] != contact || query["langpair"] != "autodetect|ru" || query["q"] != original)
                        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest));

                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(new { responseStatus = 200, responseData = new { translatedText = translation } })
                    });
                });
            var worker = Worker(services, api, translationUrl: "https://translator.test/get?de=catalog%40example.test&langpair=en%7Cde&q=old",
                provider: "MyMemory");
            await worker.RunAsync(default);
            await db.OpenLibraryRecords.ExecuteUpdateAsync(set =>
                set.SetProperty(record => record.LastCheckedAt, DateTime.UtcNow.AddDays(-2)));
            await worker.RunAsync(default);

            Assert.That(translationRequest, Is.Not.Null);
            var saved = await db.Books.AsNoTracking().SingleAsync();
            Assert.That(saved.Description, Is.EqualTo(translation), translationRequest.Query);
        });
    }

    [Test, Category("CatalogFeedAudit")]
    public async Task SecondWorkerHonorsDailyTranslationQuotaPause()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            var attempts = 0;
            var api = new SearchHandler((_, offset) => Page([OpenLibraryImportTests.Document(1, "Книга")], offset, 1),
                _ => new(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new[] { new { key = "/works/OL1W", description = "An English description." } })
                },
                _ =>
                {
                    attempts++;
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests));
                });
            OpenLibraryWorker Replica() => Worker(services, api, translationUrl: "https://translator.test/get", provider: "MyMemory");
            var first = Replica();
            var second = Replica();
            await first.RunAsync(default);
            Assert.That(attempts, Is.Zero);
            await db.OpenLibraryRecords.ExecuteUpdateAsync(set =>
                set.SetProperty(r => r.LastCheckedAt, DateTime.UtcNow.AddDays(-2)));
            await first.RunAsync(default);
            Assert.That(attempts, Is.EqualTo(1));
            await first.RunAsync(default);
            Assert.That(attempts, Is.EqualTo(1));
            await second.RunAsync(default);
            Assert.That(attempts, Is.EqualTo(1), "The other replica must share the active quota pause.");
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("Foreign summary")]
    public async Task PrefersRussianEditionDescriptionAndFallsBackToRussianWorkText(string firstEditionDescription)
    {
        await WithServicesAsync(async (services, database) =>
        {
            var documents = new[] { OpenLibraryImportTests.Document(1, "Первая"), OpenLibraryImportTests.Document(2, "Вторая") };
            var api = new SearchHandler((_, offset) => Page(documents, offset, documents.Length), query =>
            {
                using var json = JsonDocument.Parse(query);
                var root = json.RootElement;
                if (root.GetProperty("type").GetString() == "/type/edition")
                {
                    var descriptions = new List<object>();
                    if (firstEditionDescription != null)
                        descriptions.Add(new
                        {
                            key = "/books/OL1M",
                            description = firstEditionDescription
                        });
                    else
                        descriptions.Add(new
                        {
                            key = "/books/OL2M",
                            description = "This description mentions «Москва» but is in English."
                        });
                    descriptions.Add(new
                    {
                        key = "/books/OL1M",
                        description = "Русская аннотация издания."
                    });
                    return new(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(descriptions)
                    };
                }

                Assert.That(root.GetProperty("key").EnumerateArray().Select(k => k.GetString()), Is.EqualTo(new[] { "/works/OL2W" }));
                return new(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new[] { new { key = "/works/OL2W", description = new { value = "Описание произведения." } } })
                };
            });

            await Worker(services, api, limit: 2).RunAsync(default);
            var descriptions = await ((BookActivityContext)database).Books.ToDictionaryAsync(b => b.Title, b => b.Description);
            Assert.That(descriptions["Первая"], Is.EqualTo("Русская аннотация издания."));
            Assert.That(descriptions["Вторая"], Is.EqualTo("Описание произведения."));
        });
    }

    [Test]
    public async Task LabelsAndCachesTranslationsUntilTheSourceChanges()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            var original = "An English description.";
            var translated = "Русский машинный текст.";
            var posts = 0;
            var fail = true;
            var api = new SearchHandler((_, _) => Page([OpenLibraryImportTests.Document(1, "Книга")], 0, 1),
                _ => new(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new[] {
                        new { key = "/books/OL1M", description = "458 pages; 21 cm" },
                        new { key = "/works/OL1W", description = original }
                    })
                }, async request =>
                {
                    posts++;
                    var input = await request.Content!.ReadFromJsonAsync<JsonElement>();
                    Assert.That(input.GetProperty("q").GetString(), Is.EqualTo(original));
                    Assert.That(input.GetProperty("target").GetString(), Is.EqualTo("ru"));
                    return fail ? new(HttpStatusCode.ServiceUnavailable) : new(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(new
                        {
                            translatedText = translated
                        })
                    };
                });

            async Task<(string, bool)> ImportOnStartup(string url = "http://translator/translate")
            {
                await Worker(services, api, environment: "Development", translationUrl: url)
                    .RunAsync(default);
                var book = await db.Books.AsNoTracking().SingleAsync();
                return (book.Description, book.IsDescriptionMachineTranslated);
            }

            Assert.That(await ImportOnStartup("/translate"), Is.EqualTo(("Описание на русском пока отсутствует.", false)));
            Assert.That(posts, Is.Zero);
            Assert.That(await ImportOnStartup(), Is.EqualTo(("Описание на русском пока отсутствует.", false)));
            fail = false;
            Assert.That(await ImportOnStartup(), Is.EqualTo((translated, true)));
            Assert.That(await ImportOnStartup(), Is.EqualTo((translated, true)));
            Assert.That(posts, Is.EqualTo(2));

            original = "A revised English description.";
            fail = true;
            Assert.That(await ImportOnStartup(), Is.EqualTo((translated, true)));
            fail = false;
            translated = "Обновлённая аннотация.";
            Assert.That(await ImportOnStartup(), Is.EqualTo((translated, true)));
            Assert.That(posts, Is.EqualTo(4));

            original = "Готовая аннотация на русском.";
            Assert.That(await ImportOnStartup(), Is.EqualTo((original, false)));
            original = "The original is only available in English again.";
            Assert.That(await ImportOnStartup(), Is.EqualTo(("Готовая аннотация на русском.", false)));
            Assert.That(posts, Is.EqualTo(4));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task FreeTranslationBackfillsMissingBooksWithoutRepeatingDiscoveryOrSavingPartialText(bool splitBeforeSpace)
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            var original = splitBeforeSpace ? new string('a', 500) + " next"
                : string.Concat(Enumerable.Repeat("A traveller visits the café. ", 30)).Trim();
            var attempts = 0;
            var discovered = 0;
            var quota = true;
            var api = new SearchHandler((query, offset) =>
            {
                if (!query.Contains("edition_key:"))
                    discovered++;
                return Page([OpenLibraryImportTests.Document(1, "Книга")], offset, 1);
            }, _ => new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new[] { new { key = "/works/OL1W", description = original } })
            }, request =>
            {
                attempts++;
                var query = QueryHelpers.ParseQuery(request.RequestUri!.Query);
                Assert.That(System.Text.Encoding.UTF8.GetByteCount(query["q"].ToString()), Is.InRange(1, 500));
                Assert.That(query["langpair"].ToString(), Is.EqualTo(attempts % 2 == 1 ? "autodetect|ru" : "en|ru"));
                var exhausted = quota && attempts == 2;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        responseStatus = exhausted ? 429 : 200,
                        quotaFinished = exhausted,
                        responseData = new
                        {
                            translatedText = "Путешественник посещает кафе.",
                            detectedLanguage = "en"
                        }
                    })
                });
            });

            OpenLibraryWorker CreateWorker() => Worker(services, api, translationUrl: "https://translator.test/get", provider: "MyMemory");
            var worker = CreateWorker();
            await worker.RunAsync(default);
            var book = await db.Books.AsNoTracking().SingleAsync();
            Assert.That(book.Description, Is.EqualTo(OpenLibraryCatalogImporter.MissingDescription));
            Assert.That(attempts, Is.Zero);
            await db.OpenLibraryRecords.ExecuteUpdateAsync(set => set.SetProperty(r => r.LastCheckedAt, DateTime.UtcNow.AddDays(-2)));
            await worker.RunAsync(default);
            Assert.That(attempts, Is.EqualTo(2));
            Assert.That((await db.Books.AsNoTracking().SingleAsync()).Description, Is.EqualTo(book.Description));
            await worker.RunAsync(default);
            Assert.That(attempts, Is.EqualTo(2));

            quota = false;
            var retryAt = await db.OpenLibraryImportStates.Select(s => s.TranslationRetryAt).SingleAsync();
            Assert.That(retryAt, Is.EqualTo(DateTime.UtcNow.AddDays(1)).Within(TimeSpan.FromMinutes(1)));
            await db.OpenLibraryImportStates.ExecuteUpdateAsync(set =>
                set.SetProperty(s => s.TranslationRetryAt, DateTime.UtcNow.AddSeconds(-1)));
            await CreateWorker().RunAsync(default);
            var updated = await db.Books.AsNoTracking().SingleAsync();
            Assert.That(updated.Description, Is.EqualTo("Путешественник посещает кафе. Путешественник посещает кафе."));
            Assert.That(updated.IsDescriptionMachineTranslated, Is.True);
            Assert.That((await db.OpenLibraryRecords.AsNoTracking().SingleAsync()).TranslationOriginal, Is.EqualTo(original));
            Assert.That(discovered, Is.EqualTo(1));
        });
    }

    [TestCase("Development", 2)]
    [TestCase("Production", 1)]
    [TestCase("Staging", 1)]
    public async Task RestartStartsAnotherBatchOnlyInDevelopment(string environment, int expectedCount)
    {
        await WithServicesAsync(async (services, database) =>
        {
            var books = new[] { OpenLibraryImportTests.Document(1, "Первая"), OpenLibraryImportTests.Document(2, "Вторая") };
            var api = new SearchHandler((q, offset) => q.Contains("edition_key:")
                ? Page([books[0]], 0, 1)
                : Page(books.Skip(offset), offset, books.Length));
            await Worker(services, api, environment: environment).RunAsync(default);
            var restarted = Worker(services, api, environment: environment);
            await restarted.RunAsync(default);
            var requestsAfterRestart = api.Requests;
            await restarted.RunAsync(default);

            Assert.That(await ((BookActivityContext)database).Books.CountAsync(), Is.EqualTo(expectedCount));
            Assert.That(api.Requests, Is.EqualTo(requestsAfterRestart));
        });
    }

    [Test]
    public async Task DevelopmentRestartRespectsBackoffAndStartsFullBatchAtSavedOffset()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            db.OpenLibraryImportStates.Add(new()
            {
                Id = 1,
                LastSuccess = DateTime.UtcNow,
                NextAttempt = DateTime.UtcNow.AddHours(2),
                PendingCount = 1,
                SearchOffset = 7
            });
            await db.SaveChangesAsync();
            var api = new SearchHandler((_, offset) =>
            {
                Assert.That(offset, Is.EqualTo(7));
                return Page([OpenLibraryImportTests.Document(1, "Одна"), OpenLibraryImportTests.Document(2, "Другая")], offset, 12);
            });
            var worker = Worker(services, api, limit: 2, environment: Environments.Development);
            await worker.RunAsync(default);
            Assert.That(api.Requests, Is.Zero);
            await db.OpenLibraryImportStates.ExecuteUpdateAsync(set => set.SetProperty(s => s.NextAttempt, (DateTime?)null));
            await worker.RunAsync(default);
            Assert.That(await db.Books.CountAsync(), Is.EqualTo(2));
            Assert.That((await db.OpenLibraryImportStates.AsNoTracking().SingleAsync()).SearchOffset, Is.EqualTo(9));
        });
    }

    [Test]
    public async Task DiscoveryReachesNewBooksBeyondFiftyFilteredPages()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var skipped = OpenLibraryImportTests.Document(1, "Latin title");
            var book = OpenLibraryImportTests.Document(2, "Новая книга");
            var clock = new AttemptClock();
            var api = new SearchHandler((_, offset) =>
                Page(offset < 5_000 ? Enumerable.Repeat(skipped, 100) : [book], offset, 5_001));

            await Worker(services, api, clock: clock).RunAsync(default);

            Assert.That(clock.Elapsed, Is.GreaterThanOrEqualTo(TimeSpan.FromSeconds(50)));
            var db = (BookActivityContext)database;
            Assert.That(await db.Books.AnyAsync(b => b.Title == "Новая книга"), Is.True);
            Assert.That((await db.OpenLibraryImportStates.SingleAsync()).SearchOffset, Is.Zero);
        });
    }

    [Test]
    public async Task HostCancellationDoesNotEnqueueAnotherImport()
    {
        await WithServicesAsync(async (services, database) =>
        {
            using var shutdown = new CancellationTokenSource();
            var jobs = new Mock<IBackgroundJobClient>(MockBehavior.Strict);
            var api = new SearchHandler((_, _) =>
            {
                shutdown.Cancel();
                throw new OperationCanceledException(shutdown.Token);
            });

            var worker = Worker(services, api, jobs: jobs.Object);
            Assert.CatchAsync<OperationCanceledException>(() => worker.RunAsync(shutdown.Token));
            Assert.That((await ((BookActivityContext)database).OpenLibraryImportStates.SingleAsync()).LeaseId, Is.Null);
            jobs.VerifyNoOtherCalls();
        });
    }

    [TestCase(null)]
    [TestCase("manual-42")]
    public async Task TimeoutContinuesFromCommittedPageWithRemainingQuotaOnlyOnce(string manualId)
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            var clock = new AttemptClock();
            var jobs = new Mock<IBackgroundJobClient>();
            var api = new SearchHandler((query, offset) =>
            {
                Assert.That(query, Is.EqualTo("language:rus"));
                if (offset == 0)
                {
                    return Page([OpenLibraryImportTests.Document(1, "Первая")], offset, 3);
                }

                clock.Expire();
                throw new OperationCanceledException();
            });

            await Worker(services, api, limit: 2, jobs: jobs.Object, clock: clock).RunAsync(default, manualId);

            var saved = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync();
            Assert.That(saved.LeaseId, Is.Null);
            Assert.That(saved.PendingCount, Is.EqualTo(1));
            Assert.That(saved.SearchOffset, Is.EqualTo(1));
            var queued = (Hangfire.Common.Job)jobs.Invocations.Single().Arguments[0];
            var resumed = new SearchHandler((query, offset) =>
            {
                Assert.That(query, Is.EqualTo("language:rus"));
                Assert.That(offset, Is.EqualTo(1));
                return Page([OpenLibraryImportTests.Document(2, "Вторая"), OpenLibraryImportTests.Document(3, "Третья")], offset, 3);
            });
            var worker = Worker(services, resumed, limit: 2, jobs: jobs.Object);
            await (Task)queued.Method.Invoke(worker, queued.Args.ToArray());
            await (Task)queued.Method.Invoke(worker, queued.Args.ToArray());

            var completed = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync();
            Assert.That(await db.Books.CountAsync(), Is.EqualTo(2));
            Assert.That(completed.SearchOffset, Is.EqualTo(2));
            Assert.That(completed.PendingCount, Is.Zero);
            Assert.That(completed.IsManualCycle, Is.Null);
            Assert.That(completed.LastSuccess == DateTime.UnixEpoch, Is.EqualTo(manualId != null));
            Assert.That(resumed.Requests, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task TimeoutDuringShortBackoffSchedulesAfterRetryAtAndStopsIfStuck()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            var clock = new AttemptClock();
            var jobs = new Mock<IBackgroundJobClient>();
            var api = new SearchHandler((_, _) => new BackoffResponse(clock)
            {
                Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(30)) }
            });

            var earliest = clock.GetUtcNow().UtcDateTime.AddSeconds(30);
            await Worker(services, api, jobs: jobs.Object, clock: clock).RunAsync(default);

            var state = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync();
            Assert.That(state.NextAttempt, Is.GreaterThanOrEqualTo(earliest));
            var invocation = jobs.Invocations.Single();
            var scheduled = (Hangfire.States.ScheduledState)invocation.Arguments[1];
            Assert.That(scheduled.EnqueueAt, Is.GreaterThanOrEqualTo(state.NextAttempt.Value));
            await db.OpenLibraryImportStates.ExecuteUpdateAsync(set => set.SetProperty(s => s.NextAttempt, (DateTime?)null));

            var stuck = new SearchHandler((_, _) =>
            {
                clock.Expire();
                throw new OperationCanceledException();
            });
            var worker = Worker(services, stuck, jobs: jobs.Object, clock: clock);
            var queued = (Hangfire.Common.Job)invocation.Arguments[0];
            Assert.ThrowsAsync<TimeoutException>(() => (Task)queued.Method.Invoke(worker, queued.Args.ToArray()));
            Assert.That(jobs.Invocations, Has.Count.EqualTo(1));
            Assert.That((await db.OpenLibraryImportStates.AsNoTracking().SingleAsync()).LeaseId, Is.Null);
        });
    }

    [TestCase(null)]
    [TestCase("new-manual")]
    public async Task ImportAddsOneThousandNewBooksByDefaultAndSkipsDuplicates(string manualId)
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            var books = Enumerable.Range(1, 1_001)
                .Select(id => OpenLibraryImportTests.Document(id, $"Книга {id}"))
                .Prepend(OpenLibraryImportTests.Document(1, "Книга 1")).ToArray();
            var start = manualId == null ? 0 : 69_517;
            if (manualId != null)
            {
                db.OpenLibraryImportStates.Add(new()
                {
                    Id = 1,
                    IsManualCycle = true,
                    SearchOffset = start,
                    PendingCount = 652,
                    LastSuccess = DateTime.UnixEpoch
                });
                await db.SaveChangesAsync();
            }

            var api = new SearchHandler((_, offset) => Page(books.Skip(offset - start).Take(100), offset, start + books.Length));
            var worker = Worker(services, api, limit: null);
            await worker.RunAsync(default, manualId);
            await worker.RunAsync(default, manualId);

            Assert.That(await db.Books.CountAsync(), Is.EqualTo(1_000));
            var state = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync();
            Assert.That(state.SearchOffset, Is.EqualTo(start + 1_001));
            Assert.That(state.PendingCount, Is.Zero);
        });
    }

    [Test]
    public async Task ConcurrentWorkersImportOnlyOnceAndResumeAtFirstUnconsumedRowNextPeriod()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            var all = new[] { OpenLibraryImportTests.Document(1, "Первая"), OpenLibraryImportTests.Document(2, "Вторая") };
            var api = new SearchHandler((query, offset) => query.Contains("edition_key:")
                ? Page([OpenLibraryImportTests.Document(1, "Первая исправленная", 45)], 0, 1)
                : Page(all.Skip(offset), offset, all.Length));
            var worker = Worker(services, api);
            await Task.WhenAll(worker.RunAsync(default), Worker(services, api).RunAsync(default));
            await worker.RunAsync(default);
            Assert.That(api.Requests, Is.EqualTo(1));
            Assert.That(await db.Books.CountAsync(), Is.EqualTo(1));
            var state = await db.OpenLibraryImportStates.SingleAsync();
            Assert.That(state.SearchOffset, Is.EqualTo(1));
            // Yesterday's import finished after its scheduled start, less than 24 hours ago.
            var latestMorning = DateTime.UtcNow.AddHours(-5).Date.AddHours(5);
            state.LastSuccess = latestMorning.AddMinutes(-1);
            await db.SaveChangesAsync();
            await worker.RunAsync(default);
            db.ChangeTracker.Clear();
            Assert.That(await db.Books.CountAsync(), Is.EqualTo(2));
            Assert.That(await db.Books.AnyAsync(b => b.Title == "Первая исправленная" && b.OpenLibraryCoverId == 45 && b.Description == "Аннотация"), Is.True);
            Assert.That((await db.OpenLibraryImportStates.SingleAsync()).SearchOffset, Is.Zero);
            Assert.That(api.Requests, Is.EqualTo(3));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ManualImportResumesAfterBackoffWithoutChangingNextPlannedCycle(bool plannedCycleDue)
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            var books = new[] { OpenLibraryImportTests.Document(1, "Первая"), OpenLibraryImportTests.Document(2, "Вторая") };
            var throttled = true;
            var api = new SearchHandler((query, offset) =>
            {
                if (query.Contains("edition_key:"))
                    return Page([], 0, 0);

                if (throttled)
                    return new(HttpStatusCode.TooManyRequests)
                    {
                        Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromHours(2)) }
                    };

                return Page(books.Skip(offset), offset, books.Length);
            });
            var worker = Worker(services, api);
            var lastPlanned = DateTime.UtcNow.AddHours(-5).Date.AddHours(5);
            if (plannedCycleDue)
            {
                lastPlanned = lastPlanned.AddDays(-1);
            }

            db.OpenLibraryImportStates.Add(new()
            {
                Id = 1,
                LastSuccess = lastPlanned,
                LeaseUntil = DateTime.UtcNow.AddMinutes(5)
            });
            await db.SaveChangesAsync();
            await worker.RunAsync(default, manualJobId: "42");
            Assert.That(api.Requests, Is.Zero);
            await db.OpenLibraryImportStates.ExecuteUpdateAsync(set => set.SetProperty(s => s.LeaseUntil, (DateTime?)null));
            await worker.RunAsync(default, manualJobId: "42");
            await worker.RunAsync(default, manualJobId: "42");
            Assert.That(api.Requests, Is.EqualTo(1));
            Assert.That((await db.OpenLibraryImportStates.AsNoTracking().SingleAsync()).IsManualCycle, Is.True);

            throttled = false;
            await db.OpenLibraryImportStates.ExecuteUpdateAsync(set => set.SetProperty(s => s.NextAttempt, (DateTime?)null));
            await worker.RunAsync(default);
            if (plannedCycleDue)
            {
                Assert.That(await db.Books.CountAsync(), Is.EqualTo(2));
                var completed = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync();
                Assert.That(completed.LastSuccess, Is.GreaterThan(lastPlanned));
                return;
            }

            await worker.RunAsync(default);
            var state = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync();
            Assert.That(state.IsManualCycle, Is.Null);
            await worker.RunAsync(default, manualJobId: "42");
            Assert.That(state.LastSuccess, Is.EqualTo(lastPlanned));
            Assert.That(state.SearchOffset, Is.EqualTo(1));
            Assert.That(await db.Books.CountAsync(), Is.EqualTo(1));

            await db.OpenLibraryImportStates.ExecuteUpdateAsync(set => set.SetProperty(s => s.LastSuccess, lastPlanned.AddDays(-2)));
            await worker.RunAsync(default);
            Assert.That(await db.Books.CountAsync(), Is.EqualTo(2));
            Assert.That((await db.OpenLibraryImportStates.AsNoTracking().SingleAsync()).LastSuccess, Is.GreaterThan(lastPlanned));
        });
    }

    [TestCase("/books/OL1M", "Обновлённое название", 3)]
    [TestCase("/books/OL9M", "Исходное название", 1)]
    [TestCase(null, "Постороннее издание", 2)]
    public async Task RefreshSelectsEditionBySavedKey(string editionKey, string expectedTitle, int expectedCover)
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            var first = OpenLibraryImportTests.Document(1, "Исходное название", 1);
            await OpenLibraryCatalogImporter.ImportPageAsync(db, [first.ToBook()], [1], 1, default);
            await db.SaveChangesAsync();
            var record = await db.OpenLibraryRecords.SingleAsync();
            record.EditionKey = editionKey;
            await db.SaveChangesAsync();
            var updated = first with
            {
                Editions = new([
                    new("/books/OL2M", "Постороннее издание", ["rus"], 2),
                    new("/books/OL1M", "Обновлённое название", ["rus"], 3)
                ])
            };
            var api = new SearchHandler((query, _) => query == "language:rus"
                ? Page([], 0, 0)
                : Page([updated], 0, 1));

            await Worker(services, api).RunAsync(default);
            var book = await db.Books.AsNoTracking().SingleAsync();
            Assert.That(book.Title, Is.EqualTo(expectedTitle));
            Assert.That(book.OpenLibraryCoverId, Is.EqualTo(expectedCover));
        });
    }

    [Test]
    public async Task FailedSecondPageKeepsFirstPageAndCycleQuotaAcrossRetry()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            var first = OpenLibraryImportTests.Document(1, "Первая");
            var fail = true;
            var api = new SearchHandler((q, offset) =>
            {
                if (q.Contains("edition_key:"))
                    return Page([first], 0, 1);
                if (offset == 0)
                    return Page([first, first], 0, 4);
                if (fail)
                    return new HttpResponseMessage(HttpStatusCode.BadGateway);
                return Page([OpenLibraryImportTests.Document(2, "Вторая"), OpenLibraryImportTests.Document(3, "Третья")], offset, 4);
            });
            var worker = Worker(services, api, limit: 2);
            Assert.ThrowsAsync<HttpRequestException>(() => worker.RunAsync(default));
            var state = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync();
            Assert.That(state.SearchOffset, Is.EqualTo(2));
            Assert.That(state.PendingCount, Is.EqualTo(1));
            Assert.That(state.LeaseId, Is.Null);
            Assert.That(state.LastSuccess, Is.EqualTo(DateTime.UnixEpoch));
            fail = false;
            await worker.RunAsync(default, manualJobId: "resume-planned");
            await worker.RunAsync(default);
            Assert.That(await db.Books.CountAsync(), Is.EqualTo(2));
            state = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync();
            Assert.That(state.LastSuccess, Is.GreaterThan(DateTime.UnixEpoch));
            Assert.That(state.SearchOffset, Is.EqualTo(3));
            Assert.That(state.PendingCount, Is.Zero);
        });
    }

    [Test]
    public async Task ShortRefreshOutageDelaysDiscoveryWithoutMarkingOldBooksChecked()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            var old = OpenLibraryImportTests.Document(1, "Первая");
            await OpenLibraryCatalogImporter.ImportPageAsync(db, [old.ToBook()], [1], 1, default);
            await db.SaveChangesAsync();
            var record = await db.OpenLibraryRecords.SingleAsync();
            record.LastCheckedAt = DateTime.UnixEpoch;
            await db.SaveChangesAsync();

            var retryAt = DateTime.MaxValue;
            var clock = new AttemptClock();
            var api = new SearchHandler((query, offset) =>
            {
                if (query.Contains("edition_key:"))
                {
                    retryAt = clock.GetUtcNow().UtcDateTime.AddSeconds(2);
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                    {
                        Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(2)) }
                    };
                }

                Assert.That(clock.GetUtcNow().UtcDateTime, Is.GreaterThanOrEqualTo(retryAt));
                return Page([OpenLibraryImportTests.Document(2, "Вторая")], offset, 2);
            });

            await Worker(services, api, clock: clock).RunAsync(default);

            Assert.That(await db.Books.AnyAsync(b => b.Title == "Вторая"), Is.True);
            await db.Entry(record).ReloadAsync();
            Assert.That(record.LastCheckedAt, Is.EqualTo(DateTime.UnixEpoch));
            var state = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync();
            Assert.That(state.SearchOffset, Is.EqualTo(1));
            Assert.That(state.NextAttempt, Is.Null);
        });
    }

    [Test]
    public async Task RepeatedDiscoveryOutageContinuesManualImportAfterRetryAtWithRemainingQuota()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var calls = 0;
            var api = new SearchHandler((_, offset) =>
            {
                if (++calls == 2)
                {
                    return Page([OpenLibraryImportTests.Document(1, "Первая")], offset, 3);
                }

                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(1)) }
                };
            });

            var jobs = new Mock<IBackgroundJobClient>();
            await Worker(services, api, limit: 2, jobs: jobs.Object).RunAsync(default, "manual-244");

            var db = (BookActivityContext)database;
            var state = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync();
            Assert.That(await db.Books.CountAsync(), Is.EqualTo(1));
            Assert.That(state.SearchOffset, Is.EqualTo(1));
            Assert.That(state.PendingCount, Is.EqualTo(1));
            Assert.That(state.NextAttempt, Is.Not.Null);
            Assert.That(state.LeaseId, Is.Null);
            Assert.That(calls, Is.EqualTo(3));

            var firstRetry = (Hangfire.States.ScheduledState)jobs.Invocations.Single().Arguments[1];
            Assert.That(firstRetry.EnqueueAt, Is.GreaterThanOrEqualTo(state.NextAttempt.Value));
            var unavailable = new SearchHandler((_, offset) =>
            {
                Assert.That(offset, Is.EqualTo(1));
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero) }
                };
            });
            var stalled = Worker(services, unavailable, limit: 2, jobs: jobs.Object);
            foreach (var delay in new[] { 1, 2 })
            {
                var previous = (Hangfire.Common.Job)jobs.Invocations.Last().Arguments[0];
                await db.OpenLibraryImportStates.ExecuteUpdateAsync(set => set.SetProperty(s => s.NextAttempt, (DateTime?)null));
                var earliest = DateTime.UtcNow.AddMinutes(delay);
                await (Task)previous.Method.Invoke(stalled, previous.Args.ToArray());
                state = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync();
                Assert.That(state.NextAttempt, Is.GreaterThanOrEqualTo(earliest));
                Assert.That(state.PendingCount, Is.EqualTo(1));
                Assert.That(state.SearchOffset, Is.EqualTo(1));
                Assert.That(state.LeaseId, Is.Null);
            }

            Assert.That(unavailable.Requests, Is.EqualTo(4));
            var invocation = jobs.Invocations.Last();
            var scheduled = (Hangfire.States.ScheduledState)invocation.Arguments[1];
            Assert.That(scheduled.EnqueueAt, Is.GreaterThanOrEqualTo(state.NextAttempt.Value));
            await db.OpenLibraryImportStates.ExecuteUpdateAsync(set => set.SetProperty(s => s.NextAttempt, (DateTime?)null));
            var resumed = new SearchHandler((_, offset) =>
            {
                Assert.That(offset, Is.EqualTo(1));
                return Page([OpenLibraryImportTests.Document(2, "Вторая"), OpenLibraryImportTests.Document(3, "Третья")], offset, 3);
            });
            var queued = (Hangfire.Common.Job)invocation.Arguments[0];
            var worker = Worker(services, resumed, limit: 2, jobs: jobs.Object);
            await (Task)queued.Method.Invoke(worker, queued.Args.ToArray());

            var completed = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync();
            Assert.That(await db.Books.CountAsync(), Is.EqualTo(2));
            Assert.That(completed.IsManualCycle, Is.Null);
            Assert.That(completed.LastSuccess, Is.EqualTo(DateTime.UnixEpoch));
            Assert.That(jobs.Invocations, Has.Count.EqualTo(3));
        });
    }

    [Test]
    public async Task OutageWithoutRetryAfterUsesFallbackAndResetsBackoffAfterProgress()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            db.OpenLibraryImportStates.Add(new()
            {
                Id = 1,
                IsManualCycle = false,
                LastSuccess = DateTime.UnixEpoch
            });
            await db.SaveChangesAsync();
            var jobs = new Mock<IBackgroundJobClient>();
            var api = new SearchHandler((_, offset) => offset == 0
                ? Page([OpenLibraryImportTests.Document(1, "Первая")], offset, 3)
                : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            var worker = Worker(services, api, limit: 2, jobs: jobs.Object);

            var earliest = DateTime.UtcNow.AddMinutes(1);
            await worker.RunAsync(default, null, 0, 7);
            var saved = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync();
            Assert.That(saved.SearchOffset, Is.EqualTo(1));
            Assert.That(saved.NextAttempt, Is.GreaterThanOrEqualTo(earliest));
            var queued = (Hangfire.Common.Job)jobs.Invocations.Single().Arguments[0];
            await db.OpenLibraryImportStates.ExecuteUpdateAsync(set => set.SetProperty(s => s.NextAttempt, (DateTime?)null));
            await (Task)queued.Method.Invoke(worker, queued.Args.ToArray());
            Assert.That(jobs.Invocations, Has.Count.EqualTo(2));
            var next = (Hangfire.States.ScheduledState)jobs.Invocations.Last().Arguments[1];
            Assert.That(next.EnqueueAt, Is.LessThan(DateTime.UtcNow.AddMinutes(2)));
        });
    }

    [TestCase(HttpStatusCode.TooManyRequests)]
    [TestCase(HttpStatusCode.ServiceUnavailable)]
    public async Task HonorsRateLimitWithoutConsumingQuotaOrMovingCursor(HttpStatusCode status)
    {
        await WithServicesAsync(async (services, database) =>
        {
            var api = new SearchHandler((_, _) => new HttpResponseMessage(status)
            {
                Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromHours(2)) }
            });
            var jobs = new Mock<IBackgroundJobClient>();
            var worker = Worker(services, api, jobs: jobs.Object);
            await worker.RunAsync(default);
            await worker.RunAsync(default);
            var db = (BookActivityContext)database;
            var state = await db.OpenLibraryImportStates.SingleAsync();
            Assert.That(api.Requests, Is.EqualTo(1));
            Assert.That(state.NextAttempt, Is.GreaterThan(DateTime.UtcNow.AddHours(1)));
            Assert.That(state.LastSuccess, Is.EqualTo(DateTime.UnixEpoch));
            Assert.That(state.LeaseId, Is.Null);
            Assert.That(await db.Books.AnyAsync(), Is.False);
            if (status == HttpStatusCode.TooManyRequests)
            {
                Assert.That(jobs.Invocations, Is.Empty);
                return;
            }

            for (var i = 0; i <= 7; i++)
            {
                var invocation = jobs.Invocations[i];
                var scheduled = (Hangfire.States.ScheduledState)invocation.Arguments[1];
                Assert.That(scheduled.EnqueueAt, Is.GreaterThan(DateTime.UtcNow.AddHours(1)));
                var queued = (Hangfire.Common.Job)invocation.Arguments[0];
                await db.OpenLibraryImportStates.ExecuteUpdateAsync(set => set.SetProperty(s => s.NextAttempt, (DateTime?)null));
                Task Resume() => (Task)queued.Method.Invoke(worker, queued.Args.ToArray());
                if (i == 7)
                {
                    var error = Assert.CatchAsync<HttpRequestException>(Resume);
                    Assert.That(error.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
                    break;
                }

                await Resume();
            }

            Assert.That(jobs.Invocations, Has.Count.EqualTo(8));
            await db.Entry(state).ReloadAsync();
            Assert.That(state.LeaseId, Is.Null);
            Assert.That(state.NextAttempt, Is.GreaterThan(DateTime.UtcNow.AddHours(1)));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task InvalidEnvelopeDoesNotFinishAnEmptyCycle(bool prematureEmptyPage)
    {
        await WithServicesAsync(async (services, database) =>
        {
            var api = new SearchHandler((_, _) => prematureEmptyPage ? Page([], 0, 100) :
                new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { }) });
            Assert.ThrowsAsync<InvalidDataException>(() => Worker(services, api).RunAsync(default));
            var state = await ((BookActivityContext)database).OpenLibraryImportStates.SingleAsync();
            Assert.That(state.LastSuccess, Is.EqualTo(DateTime.UnixEpoch));
        });
    }

    private static HttpResponseMessage Page(IEnumerable<OpenLibrarySearchDocument> docs, int start, int numFound) =>
        new(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                docs,
                start,
                numFound
            })
        };

    private static OpenLibraryWorker Worker(IServiceProvider services, SearchHandler handler, int? limit = 1,
        string environment = "Production", string translationUrl = null, string provider = null,
        IBackgroundJobClient jobs = null, TimeProvider clock = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
        {
            ["OpenLibrary:BooksPerRun"] = limit?.ToString(),
            ["OpenLibrary:TranslationUrl"] = translationUrl,
            ["OpenLibrary:TranslationProvider"] = provider
        }).Build();
        var host = Mock.Of<IHostEnvironment>(e => e.EnvironmentName == environment);
        return new(services.GetRequiredService<IServiceScopeFactory>(), config, NullLogger<OpenLibraryWorker>.Instance,
            handler, host, jobs ?? Mock.Of<IBackgroundJobClient>(), clock ?? new AttemptClock());
    }

    private sealed class BackoffResponse(AttemptClock clock) : HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
    {
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            clock.Expire();
        }
    }

    private sealed class AttemptClock : TimeProvider
    {
        private readonly DateTimeOffset start =
            DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        public TimeSpan Elapsed
        {
            get; private set;
        }

        public override DateTimeOffset GetUtcNow() => start + Elapsed;

        public Action Expire
        {
            get; private set;
        }

        public override ITimer CreateTimer(TimerCallback callback, object state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime == TimeSpan.FromMinutes(10))
            {
                Expire = () => callback(state);
            }
            else
            {
                Assert.That(dueTime, Is.InRange(TimeSpan.Zero, TimeSpan.FromMinutes(1)));
                Elapsed += dueTime;
                callback(state);
            }

            return Mock.Of<ITimer>();
        }
    }

    private sealed class SearchHandler(Func<string, int, HttpResponseMessage> respond,
        Func<string, HttpResponseMessage> describe = null,
        Func<HttpRequestMessage, Task<HttpResponseMessage>> translate = null,
        Func<Uri, HttpResponseMessage> wikidata = null) : HttpMessageHandler, IHttpClientFactory
    {
        private int requests;
        public int Requests => requests;

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            if (uri.Host == "www.wikidata.org")
            {
                return Task.FromResult(wikidata(uri));
            }

            if (uri.AbsolutePath == "/get" && request.Method == HttpMethod.Get)
                return translate!(request);

            if (uri.AbsolutePath == "/translate" && request.Method == HttpMethod.Post)
                return translate!(request);

            if (uri.AbsolutePath == "/query.json")
            {
                if (describe != null)
                    return Task.FromResult(describe(QueryHelpers.ParseQuery(uri.Query)["query"].ToString()));
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new[] { new { key = "/works/OL1W", description = new { value = "Аннотация" } } })
                });
            }

            Assert.That(uri.AbsolutePath, Is.EqualTo("/search.json"));
            var query = QueryHelpers.ParseQuery(uri.Query);
            if (query["q"].ToString().StartsWith("author:"))
            {
                Interlocked.Increment(ref requests);
                return Task.FromResult(respond(query["q"].ToString(), 0));
            }

            Assert.That(query["fields"].ToString().Split(','), Does.Contain("subject"));
            Assert.That(query["fields"].ToString().Split(','), Does.Contain("editions.isbn"));
            Assert.That(query["q"].ToString(), Does.Contain("language:rus"));
            Interlocked.Increment(ref requests);
            return Task.FromResult(respond(query["q"].ToString(), int.Parse(query["offset"].ToString())));
        }
    }
}
