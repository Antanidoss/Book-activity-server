using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using HotChocolate.Execution;
using HotChocolate;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;

namespace BookActivity.Domain.Test;

public class ActiveBookFilterTests : BaseTest
{
    [TestCase("true", 1, 100)]
    [TestCase("false", 1, 25)]
    [TestCase("null", 2, 0)]
    public async Task CompletedFilterMatchesReadingProgress(string completed, int expectedCount, int pages)
    {
        await WithServicesAsync(async (services, db) =>
        {
            var author = await DbDataCreator.CreateAuthorAsync(db);
            var category = await DbDataCreator.CreateCategoryAsync(db);
            var first = await DbDataCreator.CreateBookAsync(db, title: "First", authorIds: new[] { author.Id }, categoryIds: new[] { category.Id });
            var second = await DbDataCreator.CreateBookAsync(db, title: "Second", authorIds: new[] { author.Id }, categoryIds: new[] { category.Id });
            db.ActiveBooks.Add(new ActiveBook(first.Id, _currentUser.Id) { ReadingFraction = 100.0 / 100 });
            db.ActiveBooks.Add(new ActiveBook(second.Id, _currentUser.Id) { ReadingFraction = 25.0 / 100 });
            await db.SaveChangesAsync();
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            var response = await executor.ExecuteAsync($"{{ activeBooks(completed: {completed}, skip: 0, take: 10) {{ totalCount items {{ readingFraction }} }} }}");
            using var json = JsonDocument.Parse(response.ToJson());
            Assert.That(json.RootElement.TryGetProperty("errors", out _), Is.False, response.ToJson());
            var books = json.RootElement.GetProperty("data").GetProperty("activeBooks");
            Assert.That(books.GetProperty("totalCount").GetInt32(), Is.EqualTo(expectedCount));
            if (expectedCount == 1)
                Assert.That(books.GetProperty("items")[0].GetProperty("readingFraction").GetDouble(), Is.EqualTo(pages / 100.0));
        });
    }
    [Test]
    public async Task PageFreeBooksUseFractionForCompletionFilter()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var author = await DbDataCreator.CreateAuthorAsync(db);
            var category = await DbDataCreator.CreateCategoryAsync(db);
            var first = await DbDataCreator.CreateBookAsync(db, title: "First EPUB", authorIds: new[] { author.Id }, categoryIds: new[] { category.Id });
            var second = await DbDataCreator.CreateBookAsync(db, title: "Second EPUB", authorIds: new[] { author.Id }, categoryIds: new[] { category.Id });
            db.ActiveBooks.Add(new ActiveBook(first.Id, _currentUser.Id) { ReadingFraction = 1 });
            db.ActiveBooks.Add(new ActiveBook(second.Id, _currentUser.Id) { ReadingFraction = .5 });
            await db.SaveChangesAsync();
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            foreach (var completed in new[] { "true", "false" })
            {
                var response = await executor.ExecuteAsync($"{{ activeBooks(completed: {completed}, skip: 0, take: 10) {{ totalCount }} }}");
                using var json = JsonDocument.Parse(response.ToJson());
                Assert.That(json.RootElement.GetProperty("data").GetProperty("activeBooks").GetProperty("totalCount").GetInt32(), Is.EqualTo(1), response.ToJson());
            }
        });
    }
}

