using BookActivity.Common.Test;
using BookActivity.Domain.Cache;
using BookActivity.Domain.Commands.BookOpinionCommads;
using BookActivity.Domain.Dna;
using BookActivity.Domain.Models;
using HotChocolate;
using HotChocolate.Execution;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;

namespace BookActivity.Domain.Test;

public class CatalogCacheTests : BaseTest
{
    private static async Task<JsonElement> Query(IServiceProvider services, string query)
    {
        var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
        var result = (await executor.ExecuteAsync(query)).ToJson();
        using var json = JsonDocument.Parse(result);
        Assert.That(json.RootElement.TryGetProperty("errors", out _), Is.False, result);
        return json.RootElement.GetProperty("data").Clone();
    }

    [Test]
    public async Task OverlappingBatchesLoadOnlyMissingKeysAndCannotRestoreAnInvalidatedValue()
    {
        using var cache = new CatalogCache();
        var loading = new TaskCompletionSource<Dictionary<int, int>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ttl = TimeSpan.FromMinutes(10);
        var first = cache.GetManyAsync<int, int>(CatalogPart.Rating, [1, 2], ttl, _ => loading.Task, default);
        var second = cache.GetManyAsync<int, int>(CatalogPart.Rating, [2, 3], ttl, ids =>
        {
            Assert.That(ids, Is.EqualTo(new[] { 3 }));
            return Task.FromResult(new Dictionary<int, int> { [3] = 4 });
        }, default);
        Assert.That(second.IsCompleted, Is.False);
        cache.Remove(CatalogPart.Rating, 1);
        await cache.GetAsync(CatalogPart.Rating, 1, ttl, () => Task.FromResult(5), default);
        loading.SetResult(new()
        {
            [1] = 1,
            [2] = 2
        });
        await first;
        Assert.That((await second)[2], Is.EqualTo(2));
        var last = await cache.GetManyAsync<int, int>(CatalogPart.Rating, [1, 2, 3, 4], ttl, ids =>
        {
            Assert.That(ids, Is.EqualTo(new[] { 4 }));
            return Task.FromResult(new Dictionary<int, int> { [4] = 3 });
        }, default);
        Assert.That(last[1], Is.EqualTo(5));
    }

    [Test]
    public Task CardSuggestionsAndTagsRefreshOnlyAfterCommit() =>
        WithServicesAsync(async (services, db) =>
        {
            var author = await DbDataCreator.CreateAuthorAsync(db, "Лев", "Толстой");
            author.OriginalName = "Leo Tolstoy";
            var category = await DbDataCreator.CreateCategoryAsync(db, "Роман");
            var book = await DbDataCreator.CreateBookAsync(db, "Мир", authorIds: [author.Id],
                categoryIds: [category.Id]);
            var query = $$"""
                {
                  authors: authorSuggestions(name: "TOLST", take: 4) { items { firstName surname } }
                  categories: categorySuggestions(title: "РОМ", take: 20) { items { title } }
                  bookById: bookDetails(bookId: "{{book.Id}}") {
                    id title description isbn isDescriptionMachineTranslated
                    bookAuthors { author { firstName surname } }
                    bookCategories { category { title } }
                  }
                  tagSuggestions(title: "ПРИР", take: 20)
                  bookTags(bookId: "{{book.Id}}")
                }
                """;
            var before = await Query(services, query);
            Assert.That(before.GetProperty("authors").GetProperty("items")[0].GetProperty("firstName")
                .GetString(), Is.EqualTo("Лев"));
            Assert.That(before.GetProperty("categories").GetProperty("items").GetArrayLength(), Is.EqualTo(1));
            Assert.That(before.GetProperty("bookTags").GetArrayLength(), Is.Zero);
            using (var sql = new SqlCapture(db.Database.GetDbConnection().Database))
            {
                await Query(services, query);
                Assert.That(sql.Commands, Is.Empty);
            }

            await using var tx = await db.Database.BeginTransactionAsync();
            author.OriginalName = "Leo";
            category.Title = "Классика";
            book.Title = "Война и мир";
            await db.SaveChangesAsync();
            var tag = BookTag.Parse("Природа");
            db.BookTags.Add(tag);
            var analysis = new BookAnalysis { BookId = book.Id };
            analysis.Complete(book.TimeOfUpdate, [], [tag.Key]);
            db.BookAnalyses.Add(analysis);
            await db.SaveChangesAsync();
            Assert.That((await Query(services, query)).ToString(), Is.EqualTo(before.ToString()));
            await tx.CommitAsync();
            var after = await Query(services, query);
            Assert.That(after.GetProperty("authors").GetProperty("items").GetArrayLength(), Is.Zero);
            Assert.That(after.GetProperty("categories").GetProperty("items").GetArrayLength(), Is.Zero);
            var card = after.GetProperty("bookById")[0];
            Assert.That(card.GetProperty("title").GetString(), Is.EqualTo(book.Title));
            Assert.That(card.GetProperty("bookCategories")[0].GetProperty("category").GetProperty("title")
                .GetString(), Is.EqualTo(category.Title));
            Assert.That(after.GetProperty("tagSuggestions")[0].GetString(), Is.EqualTo(tag.Name));
            Assert.That(after.GetProperty("bookTags")[0].GetString(), Is.EqualTo(tag.Name));
            category.Title = "История";
            await db.SaveChangesAsync();
            var updated = await Query(services, query);
            Assert.That(updated.GetProperty("tagSuggestions").GetArrayLength(), Is.Zero);
            Assert.That(updated.GetProperty("bookTags").GetArrayLength(), Is.Zero);
        });

    [Test]
    public Task MovingAnAuthorRefreshesBothCards() =>
        WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var target = await DbDataCreator.CreateBookAsync(db, "Another book", authorIds: [],
                categoryIds: [book.BookCategories.First().CategoryId]);
            var query = $$"""
                {
                  old: bookDetails(bookId: "{{book.Id}}") { bookAuthors { author { id } } }
                  next: bookDetails(bookId: "{{target.Id}}") { bookAuthors { author { id } } }
                }
                """;
            await Query(services, query);
            book.BookAuthors.Single().BookId = target.Id;
            await db.SaveChangesAsync();
            var updated = await Query(services, query);
            Assert.That(updated.GetProperty("old")[0].GetProperty("bookAuthors").GetArrayLength(), Is.Zero);
            Assert.That(updated.GetProperty("next")[0].GetProperty("bookAuthors").GetArrayLength(), Is.EqualTo(1));
        });

    [Test]
    public Task RatingsFollowAddsEditsAndDeletesWithoutCachingViewerState() =>
        WithServicesAsync(async (services, db) =>
        {
            var book = await DbDataCreator.CreateBookAsync(db);
            var query = """
                { books(take: 10) { items { averageRating bookOpinionsCount isActiveBook hasOpinion } } }
                """;
            async Task AssertSummary(float rating, int count, bool active)
            {
                var response = await Query(services, query);
                var item = response.GetProperty("books").GetProperty("items")[0];
                Assert.That(item.GetProperty("averageRating").GetSingle(), Is.EqualTo(rating));
                Assert.That(item.GetProperty("bookOpinionsCount").GetInt32(), Is.EqualTo(count));
                Assert.That(item.GetProperty("isActiveBook").GetBoolean(), Is.EqualTo(active));
                Assert.That(item.GetProperty("hasOpinion").GetBoolean(), Is.EqualTo(count > 0));
            }

            await AssertSummary(0, 0, false);
            var opinion = new BookOpinion(3, "one", _currentUser.Id, book.Id);
            db.BookOpinions.Add(opinion);
            await db.SaveChangesAsync();
            await AssertSummary(3, 1, false);
            db.ActiveBooks.Add(new ActiveBook(book.Id, _currentUser.Id));
            await db.SaveChangesAsync();
            using (var sql = new SqlCapture(db.Database.GetDbConnection().Database))
            {
                await AssertSummary(3, 1, true);
                Assert.That(sql.Commands.Any(s => s.Contains("avg(", StringComparison.OrdinalIgnoreCase)), Is.False);
            }

            var sender = services.GetRequiredService<ISender>();
            await sender.Send(new EditBookOpinion(opinion.Id, _currentUser.Id, 5, "two"));
            await AssertSummary(5, 1, true);
            await sender.Send(new DeleteBookOpinion(opinion.Id, _currentUser.Id));
            await AssertSummary(0, 0, true);
        });
}
