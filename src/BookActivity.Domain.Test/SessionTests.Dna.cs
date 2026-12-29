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
using Hangfire;
using Hangfire.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    private const string DnaUrl = "/api/dna";
    private const string ViewerHeader = "X-Expected-User-Id";

    [Test]
    public async Task PublicBookTagsAndCatalogFilterWorkWithoutDnaAndHideStaleResults()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var horror = BookTag.Parse("Хоррор");
            var mystery = BookTag.Parse("Мистика");
            db.BookTags.AddRange(horror, mystery);
            var first = await DbDataCreator.CreateBookAsync(db, "First Night", authorIds: [], categoryIds: []);
            foreach (var title in new[] { first.Title, "Last Night", "Night", "Dawn" })
            {
                var book = title == first.Title ? first :
                    await DbDataCreator.CreateBookAsync(db, title, authorIds: [], categoryIds: []);
                var analysis = new BookAnalysis { BookId = book.Id };
                analysis.Complete(book.TimeOfUpdate, [], title == "Night" ? [mystery.Key] : [horror.Key]);
                db.BookAnalyses.Add(analysis);
            }

            await db.SaveChangesAsync();
            async Task<JsonElement> Query()
            {
                var response = await client.PostAsJsonAsync("/graphql", new
                {
                    query = """
                        query Tags($bookId: UUID!, $tag: String) {
                          bookTags(bookId: $bookId)
                          books(tag: $tag, search: "night", order: { title: ASC }, take: 1) {
                            totalCount items { title }
                          }
                          unknown: books(tag: "хор", take: 1) { totalCount }
                        }
                        """,
                    variables = new
                    {
                        bookId = first.Id,
                        tag = " Horror "
                    }
                });
                var result = await response.Content.ReadFromJsonAsync<JsonElement>();
                Assert.That(result.TryGetProperty("errors", out _), Is.False, result.ToString());
                return result.GetProperty("data");
            }

            var data = await Query();
            Assert.That(data.GetProperty("bookTags")[0].GetString(), Is.EqualTo(horror.Name));
            Assert.That(data.GetProperty("books").GetProperty("totalCount").GetInt32(), Is.EqualTo(2));
            Assert.That(data.GetProperty("books").GetProperty("items")[0].GetProperty("title").GetString(),
                Is.EqualTo(first.Title));
            Assert.That(data.GetProperty("unknown").GetProperty("totalCount").GetInt32(), Is.Zero);
            first.Description = "Different story";
            await db.SaveChangesAsync();
            data = await Query();
            Assert.That(data.GetProperty("bookTags").GetArrayLength(), Is.Zero);
            Assert.That(data.GetProperty("books").GetProperty("totalCount").GetInt32(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task PublicBookTagsCombineTopicsAndFormatsWithOneFilterAndNoScaleLabels()
    {
        await WithApi(async (client, services) =>
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var topic = BookTag.Parse("Маркетинг");
            var cases = BookTag.Parse("Разбор кейсов");
            db.BookTags.AddRange(topic, cases, BookTag.Parse("Без книг"));
            var mixed = await DbDataCreator.CreateBookAsync(db, "Mixed", authorIds: [], categoryIds: []);
            var analysis = new BookAnalysis { BookId = mixed.Id };
            analysis.Complete(mixed.TimeOfUpdate, [], [topic.Key, cases.Key],
                new ReadingStyle(["business"], [], ["applied", "beginner", "cases", "checklists"]));
            db.BookAnalyses.Add(analysis);
            var formatOnly = await StyleBook(db, "Format", "business", [], "cases", "unknown");
            await db.SaveChangesAsync();
            async Task<JsonElement> Query()
            {
                var response = await client.PostAsJsonAsync("/graphql", new
                {
                    query = """
                        query Tags($mixed: UUID!, $format: UUID!, $tags: [String!]!) {
                          tagSuggestions(title: "", take: 20)
                          partial: tagSuggestions(title: "КЕЙС", take: 1)
                          invalid: tagSuggestions(title: "", take: 0)
                          selected: books(tags: $tags, take: 1) { totalCount }
                          formats: books(tags: ["Чек-листы", "Прикладная"], take: 5) { totalCount }
                          mixed: bookTags(bookId: $mixed)
                          format: bookTags(bookId: $format)
                          cases: books(tag: " разбор   КЕЙСОВ ", take: 5) { totalCount }
                          lists: books(tag: "Чек‑листы", take: 5) { totalCount }
                          hidden: books(tag: "Прикладная", take: 5) { totalCount }
                        }
                        """,
                    variables = new
                    {
                        mixed = mixed.Id,
                        format = formatOnly.Id,
                        tags = new[] { "маркетинг", "Разбор кейсов" }
                    }
                });
                var result = await response.Content.ReadFromJsonAsync<JsonElement>();
                Assert.That(result.TryGetProperty("errors", out _), Is.False, result.ToString());
                return result.GetProperty("data");
            }

            var data = await Query();
            Assert.That(data.GetProperty("tagSuggestions").Deserialize<string[]>(),
                Is.EqualTo(new[] { "Маркетинг", "Разбор кейсов", "Чек-листы" }));
            Assert.That(data.GetProperty("partial").Deserialize<string[]>(), Is.EqualTo(new[] { "Разбор кейсов" }));
            Assert.That(data.GetProperty("invalid").GetArrayLength(), Is.Zero);
            Assert.That(data.GetProperty("selected").GetProperty("totalCount").GetInt32(), Is.EqualTo(2));
            Assert.That(data.GetProperty("formats").GetProperty("totalCount").GetInt32(), Is.EqualTo(1));
            Assert.That(data.GetProperty("mixed").Deserialize<string[]>(),
                Is.EqualTo(new[] { "Маркетинг", "Разбор кейсов", "Чек-листы" }));
            Assert.That(data.GetProperty("format").Deserialize<string[]>(), Is.EqualTo(new[] { "Разбор кейсов" }));
            Assert.That(data.GetProperty("cases").GetProperty("totalCount").GetInt32(), Is.EqualTo(2));
            Assert.That(data.GetProperty("lists").GetProperty("totalCount").GetInt32(), Is.EqualTo(1));
            Assert.That(data.GetProperty("hidden").GetProperty("totalCount").GetInt32(), Is.Zero);
            await Login(client);
            formatOnly.Description = "Новая аннотация";
            await db.SaveChangesAsync();
            data = await Query();
            Assert.That(data.GetProperty("format").GetArrayLength(), Is.Zero);
            Assert.That(data.GetProperty("cases").GetProperty("totalCount").GetInt32(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task InterestsArePrivateAndWeightedEvenWithoutTraits()
    {
        await WithApi(async (client, services) =>
        {
            Assert.That((await client.GetAsync(DnaUrl)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            await Login(client);
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var started = BookTag.Parse("Маркетинг");
            var finished = BookTag.Parse("Программирование");
            var shared = BookTag.Parse("Стартапы");
            var ignored = BookTag.Parse("Хоррор");
            var format = BookTag.Parse("Разбор кейсов");
            db.BookTags.AddRange(started, finished, shared, ignored, format);
            async Task Add(string title, double progress, float grade, params string[] keys)
            {
                var book = await DbDataCreator.CreateBookAsync(db, title, authorIds: [], categoryIds: []);
                var analysis = new BookAnalysis { BookId = book.Id };
                analysis.Complete(book.TimeOfUpdate, [], keys);
                db.BookAnalyses.Add(analysis);
                db.ActiveBooks.Add(new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = progress });
                db.BookOpinions.Add(new BookOpinion(grade, title, _currentUser.Id, book.Id));
            }

            await Add("Started", 0.3, 4.5f, started.Key, shared.Key);
            await Add("Finished", 1, 4, finished.Key, shared.Key, format.Key);
            await Add("Low rating", 1, 3.5f, ignored.Key);
            await Add("Not started", 0, 5, ignored.Key);
            await db.SaveChangesAsync();
            var profile = await client.GetFromJsonAsync<JsonElement>(DnaUrl);
            Assert.That(profile.GetProperty("sections").GetArrayLength(), Is.Zero);
            Assert.That(profile.GetProperty("interests").Deserialize<string[]>(),
                Is.EqualTo(new[] { shared.Name, finished.Name, started.Name }));
        });
    }

    [Test]
    public async Task DnaIncludesStartedFavoritesOnceAndOnlyAllowsFeedbackAfterCompletion()
    {
        await WithApi(async (client, services) =>
        {
            await Login(client);
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await DbDataCreator.CreateBookAsync(db, "Спроси маму");
            var active = new ActiveBook(book.Id, _currentUser.Id);
            db.ActiveBooks.Add(active);
            db.BookOpinions.Add(new BookOpinion(4.5f, "Полезно", _currentUser.Id, book.Id));
            var other = new AppUser("Other", "other@example.org");
            db.Users.Add(other);
            db.ActiveBooks.Add(new ActiveBook(book.Id, other.Id) { ReadingFraction = 1 });
            await db.SaveChangesAsync();
            Assert.That((await client.GetFromJsonAsync<ReaderDna>(DnaUrl)).Favorites, Is.Zero);

            active.ReadingFraction = 0.372;
            var newer = new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 0.1 };
            db.ActiveBooks.Add(newer);
            await db.SaveChangesAsync();
            var profile = await client.GetFromJsonAsync<ReaderDna>(DnaUrl);
            Assert.That(profile.Completed, Is.Zero);
            Assert.That(profile.Favorites, Is.EqualTo(1));
            Assert.That(profile.Sections, Is.Empty);
            var data = await client.GetFromJsonAsync<JsonElement>(DnaUrl);
            Assert.That(data.GetProperty("inProgress").GetInt32(), Is.EqualTo(1));

            var analysis = new BookAnalysis { BookId = book.Id };
            analysis.Complete(book.TimeOfUpdate, [
                new DnaTrait("practice", 4, "Применение."),
                new DnaTrait("cases", 4, "Примеры."),
                new DnaTrait("methods", 5, "Методика.")
            ], [], new ReadingStyle(["business"], [5, 0, 0, 0, 0], []));
            db.BookAnalyses.Add(analysis);
            await db.SaveChangesAsync();
            profile = await client.GetFromJsonAsync<ReaderDna>(DnaUrl);
            var section = profile.Sections.Single();
            Assert.That(section.Group, Is.EqualTo("business"));
            Assert.That(section.Traits, Is.Empty);
            Assert.That(section.Axes.Single().Examples.Single().Grade, Is.EqualTo(4.5f));
            var url = $"{DnaUrl}/books/{book.Id}";
            Assert.That((await client.GetFromJsonAsync<BookDna>(url + "?adaptive=true")).Match, Is.Null);
            client.DefaultRequestHeaders.Add(ViewerHeader, _currentUser.Id.ToString());
            var input = new DnaFeedback(["steps"], null, null);
            Assert.That((await client.PutAsJsonAsync(url + "/feedback", input)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

            newer.ReadingFraction = 1;
            await db.SaveChangesAsync();
            (await client.PutAsJsonAsync(url + "/feedback", input)).EnsureSuccessStatusCode();
            profile = await client.GetFromJsonAsync<ReaderDna>(DnaUrl);
            Assert.That(profile.Favorites, Is.EqualTo(1));
            Assert.That(profile.Completed, Is.EqualTo(1));
            Assert.That(profile.Sections.Single().Traits, Is.Empty);
            data = await client.GetFromJsonAsync<JsonElement>(DnaUrl);
            Assert.That(data.GetProperty("inProgress").GetInt32(), Is.Zero);

            active.ReadingFraction = 1;
            await db.SaveChangesAsync();
            Assert.That((await client.GetFromJsonAsync<BookDna>(url)).Feedback?.Liked, Is.EqualTo(input.Liked));
            profile = await client.GetFromJsonAsync<ReaderDna>(DnaUrl);
            Assert.That(profile.Sections.Single().Axes.Single().Total, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task DnaWeightsFinishedBooksTwiceAsMuchForTraitsAndMatches()
    {
        await WithApi(async (client, services) =>
        {
            await Login(client);
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            async Task<Book> Add(string title, int characters, int humor)
            {
                var book = await DbDataCreator.CreateBookAsync(db, title, authorIds: [], categoryIds: []);
                var analysis = new BookAnalysis { BookId = book.Id };
                analysis.Complete(book.TimeOfUpdate, [
                    new DnaTrait("characters", characters, "Герои."),
                    new DnaTrait("humor", humor, "Юмор."),
                    new DnaTrait("style", 3, "Стиль.")
                ]);
                db.BookAnalyses.Add(analysis);
                return book;
            }

            var first = await Add("Reading", 5, 3);
            var second = await Add("Finished", 3, 5);
            var next = await Add("Next", 3, 5);
            var weak = await Add("Weak", 1, 5);
            var unknown = await Add("Unknown", 0, 5);
            var reading = new ActiveBook(first.Id, _currentUser.Id) { ReadingFraction = 0.372 };
            db.ActiveBooks.Add(reading);
            db.ActiveBooks.Add(new ActiveBook(second.Id, _currentUser.Id) { ReadingFraction = 1 });
            db.BookOpinions.AddRange(new BookOpinion(4.5f, "Reading", _currentUser.Id, first.Id),
                new BookOpinion(4, "Done", _currentUser.Id, second.Id));
            await db.SaveChangesAsync();

            var profile = await client.GetFromJsonAsync<ReaderDna>(DnaUrl);
            Assert.That(profile.Favorites, Is.EqualTo(2));
            Assert.That(profile.Traits.Select(t => t.Key), Is.EqualTo(new[] { "humor", "characters" }));
            Assert.That(profile.Traits.All(t => t.Count == 1 && t.Total == 2), Is.True);
            var url = $"{DnaUrl}/books/{next.Id}";
            Assert.That((await client.GetFromJsonAsync<BookDna>(url)).Match, Is.EqualTo(83));
            var low = await client.GetFromJsonAsync<BookDna>($"{DnaUrl}/books/{weak.Id}");
            var missing = await client.GetFromJsonAsync<BookDna>($"{DnaUrl}/books/{unknown.Id}");
            Assert.That(low.Match, Is.EqualTo(67));
            Assert.That(missing.Match, Is.EqualTo(100));
            Assert.That(low.Traits.Single(t => t.Key == "characters").Score, Is.EqualTo(1));
            Assert.That(missing.Traits.Any(t => t.Key == "characters"), Is.False);
            reading.ReadingFraction = 1;
            (await db.BookReadings.SingleAsync(r => r.ActiveBookId == reading.Id)).FinishedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            Assert.That((await client.GetFromJsonAsync<BookDna>(url)).Match, Is.EqualTo(75));
            reading.ReadingNumber = 2;
            reading.ReadingFraction = 0.05;
            await db.SaveChangesAsync();
            Assert.That((await client.GetFromJsonAsync<BookDna>(url)).Match, Is.EqualTo(75));
        });
    }

    [Test]
    public async Task DnaSeparatesFavoriteGenresAndSkipsUnrelatedPreferencesInMatches()
    {
        await WithApi(async (client, services) =>
        {
            await Login(client);
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            async Task<Book> Add(string title, bool favorite, params string[] keys)
            {
                var book = await DbDataCreator.CreateBookAsync(db, title, authorIds: [], categoryIds: []);
                var analysis = new BookAnalysis { BookId = book.Id };
                var style = favorite && keys.Contains("practice")
                    ? new ReadingStyle(["business"], [5, 0, 0, 0, 0], []) : null;
                analysis.Complete(book.TimeOfUpdate, keys.Select(k => new DnaTrait(k, 5, "Подтверждение.")).ToArray(),
                    style: style);
                db.BookAnalyses.Add(analysis);
                if (favorite)
                {
                    db.ActiveBooks.Add(new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 1 });
                    db.BookOpinions.Add(new BookOpinion(5, "Отлично", _currentUser.Id, book.Id));
                }

                await db.SaveChangesAsync();
                return book;
            }

            await Add("Роман", true, "characters", "choices", "humor", "style");
            var favorite = await Add("Маркетинг", true, "practice", "methods", "cases");
            var business = await Add("Общение с клиентами", false, "practice", "methods", "cases");
            await Add("Проза", false, "characters", "choices", "humor");
            var mixed = await Add("Научные методы в бизнесе", false, "research", "depth", "practice", "cases");
            var unknown = await Add("Физика", false, "research", "discoveries", "depth");
            client.DefaultRequestHeaders.Add(ViewerHeader, _currentUser.Id.ToString());
            var feedback = new DnaFeedback(["psychology"], null, null);
            (await client.PutAsJsonAsync($"{DnaUrl}/books/{favorite.Id}/feedback", feedback)).EnsureSuccessStatusCode();
            var legacy = await client.GetFromJsonAsync<BookDna>($"{DnaUrl}/books/{business.Id}");
            Assert.That(legacy.SharedTraits, Is.Empty);
            Assert.That(legacy.Traits, Is.Empty);
            Assert.That(legacy.Axes, Is.Null, "Pending style analysis must not offer unsupported ratings.");
            var detail = await client.GetFromJsonAsync<BookDna>($"{DnaUrl}/books/{business.Id}?adaptive=true");
            Assert.That(detail.Match, Is.EqualTo(100));
            Assert.That(detail.SharedTraits, Is.EquivalentTo(new[] { "practice", "cases" }));
            var book = await client.GetFromJsonAsync<JsonElement>($"{DnaUrl}/books/{mixed.Id}?adaptive=true");
            Assert.That(book.GetProperty("groups").Deserialize<string[]>(),
                Is.EquivalentTo(new[] { "business", "science" }));
            Assert.That(book.GetProperty("match").GetInt32(), Is.EqualTo(100));
            Assert.That((await client.GetFromJsonAsync<BookDna>($"{DnaUrl}/books/{unknown.Id}?adaptive=true")).Match, Is.Null);

            var profile = await client.GetFromJsonAsync<JsonElement>(DnaUrl);
            var sections = profile.GetProperty("sections").EnumerateArray()
                .ToDictionary(section => section.GetProperty("group").GetString());
            Assert.That(sections.Keys, Is.EquivalentTo(new[] { "business", "fiction" }));
            Assert.That(profile.TryGetProperty("recommendation", out _), Is.False);
            Assert.That(sections.Values.Any(s => s.TryGetProperty("recommendation", out _)), Is.False);
            var section = sections["business"];
            Assert.That(section.GetProperty("traits").GetArrayLength(), Is.Zero);
            Assert.That(section.GetProperty("axes")[0].GetProperty("key").GetString(), Is.EqualTo("application"));
            Assert.That(sections["fiction"].GetProperty("axes").GetArrayLength(), Is.Zero);
            Assert.That(profile.GetProperty("traits").EnumerateArray().Select(t => t.GetProperty("key").GetString()),
                Is.EquivalentTo(new[] { "characters", "choices", "humor", "style" }));
        });
    }

    [Test]
    public async Task DnaLegacyAnalysisCannotLeakIntoProfilesOrBookDetails()
    {
        await WithApi(async (client, services) =>
        {
            await Login(client);
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            var book = await DbDataCreator.CreateBookAsync(db);
            db.ActiveBooks.Add(new ActiveBook(book.Id, _currentUser.Id) { ReadingFraction = 1 });
            db.BookOpinions.Add(new BookOpinion(5, "Полезно", _currentUser.Id, book.Id));
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO book_analyses ("BookId", "SourceUpdatedAt", "Scores", "Reasons")
                VALUES ({book.Id}, now(), ARRAY[5,1,1,1,1,1,1,1], array_fill('old'::text, ARRAY[8]))
                """);
            var detail = await client.GetFromJsonAsync<BookDna>($"{DnaUrl}/books/{book.Id}");
            Assert.That(detail.Traits, Is.Empty);
            Assert.That(detail.Completed, Is.True);
            Assert.That((await client.GetFromJsonAsync<ReaderDna>(DnaUrl)).Traits, Is.Empty);
        });
    }

    [TestCase(null, 500)]
    [TestCase("1", 1)]
    public async Task HangfireAnalyzesBookWithoutOpenLibraryAndStopsAtDailyLimit(string setting, int limit)
    {
        Guid bookId = default;
        await WithServicesAsync(async (_, db) =>
        {
            db.DnaUsage.Add(new DnaUsage { Day = DateOnly.FromDateTime(DateTime.UtcNow), Requests = limit - 1 });
            await DbDataCreator.CreateBookAsync(db, "Second", "Ожидает анализа.", [], []);
            bookId = (await DbDataCreator.CreateBookAsync(db,
                description: "Ирония и сдержанные эмоции. Сложные герои.")).Id;
        });
        var traits = OpenAiBookAnalyzerTests.Fiction();
        using var http = OpenAiBookAnalyzerTests.Client(OpenAiBookAnalyzerTests.Reply(JsonSerializer.Serialize(traits)));
        await WithApi(async (client, services) =>
        {
            using var connection = services.GetRequiredService<JobStorage>().GetConnection();
            var job = connection.GetRecurringJobs().Single();
            Assert.That(job.Id, Is.EqualTo("book-dna"));
            Assert.That(job.Cron, Is.EqualTo(Cron.Minutely()));
            var jobs = services.GetRequiredService<IRecurringJobManager>();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            for (var i = 0; i < 2; i++)
            {
                jobs.Trigger(job.Id);
                var id = connection.GetRecurringJobs().Single().LastJobId;
                while (connection.GetStateData(id)?.Name != "Succeeded")
                {
                    await Task.Delay(100, timeout.Token);
                }
            }

            await Login(client);
            var dna = await client.GetFromJsonAsync<BookDna>($"{DnaUrl}/books/{bookId}", timeout.Token);
            Assert.That(dna.Traits.Select(t => t.Key), Is.EquivalentTo(new[] { "characters", "emotion", "humor" }));
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
            Assert.That((await db.DnaUsage.SingleAsync()).Requests, Is.EqualTo(limit));
            Assert.That(await db.BookAnalyses.CountAsync(), Is.EqualTo(1));
        }, host => host.ConfigureAppConfiguration(config => config.AddInMemoryCollection(
                new Dictionary<string, string>
                {
                    ["OpenAI:ApiKey"] = "fake",
                    ["OpenAI:DailyLimit"] = setting,
                    ["OpenLibrary:Enabled"] = "false"
                }))
            .ConfigureServices(services => services.AddSingleton(provider =>
                new OpenAiBookAnalyzer(http, provider.GetRequiredService<IConfiguration>()))));
    }

    [TestCase("", "500")]
    [TestCase("fake", "0")]
    [TestCase("fake", "invalid")]
    public async Task DisabledDnaAndImportLeaveHangfireOff(string key, string limit)
    {
        await WithApi((_, services) =>
        {
            Assert.That(services.GetService<JobStorage>(), Is.Null);
            return Task.CompletedTask;
        }, host => host.ConfigureAppConfiguration(config => config.AddInMemoryCollection(
            new Dictionary<string, string>
            {
                ["OpenAI:ApiKey"] = key,
                ["OpenAI:DailyLimit"] = limit,
                ["OpenLibrary:Enabled"] = "false"
            })));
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
                analysis.Complete(book.TimeOfUpdate, [
                    new DnaTrait("characters", 4, "Сложный герой."),
                    new DnaTrait("humor", 3, "Ирония."),
                    new DnaTrait("emotion", 3, "Чувства.")
                ]);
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
            Assert.That(trait.Examples[0].CoverUrl, Does.StartWith($"/api/books/{first.Id}/cover?v="));
            var detail = await client.GetFromJsonAsync<BookDna>($"{DnaUrl}/books/{next.Id}");
            Assert.That(detail.Match, Is.EqualTo(75));
            Assert.That(detail.SharedTraits, Is.EqualTo(new[] { "characters" }));
            Assert.That(detail.Traits.First().Reason, Is.EqualTo("Сложный герой."));
            Assert.That((await client.GetFromJsonAsync<BookDna>($"{DnaUrl}/books/{first.Id}")).Match, Is.Null);

            client.DefaultRequestHeaders.Add(ViewerHeader, _currentUser.Id.ToString());
            var input = new DnaFeedback(["characters", "style"], "slow", null);
            (await client.PutAsJsonAsync($"{DnaUrl}/books/{second.Id}/feedback", input)).EnsureSuccessStatusCode();
            next.Description = "Edited";
            await db.SaveChangesAsync();
            profile = await client.GetFromJsonAsync<ReaderDna>(DnaUrl);
            Assert.That(profile.Traits[0].Count, Is.EqualTo(2));
            Assert.That(profile.Traits[1].Key, Is.EqualTo("style"));
            Assert.That((await client.GetFromJsonAsync<BookDna>($"{DnaUrl}/books/{next.Id}")).Match, Is.Null);
        });
    }
}
