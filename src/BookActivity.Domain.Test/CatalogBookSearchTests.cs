using BookActivity.Common.Test;
using BookActivity.Domain.Dna;
using BookActivity.Domain.Models;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;

namespace BookActivity.Domain.Test;

public class CatalogBookSearchTests : BaseTest
{
    [Test]
    public async Task SearchesPartialTopicAndFormatTagsWithoutMatchingOtherBooks()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var topic = BookTag.Parse("Маркетинг");
            db.BookTags.Add(topic);
            var tagged = new Book("Tagged", "", [], []);
            var analysis = new BookAnalysis { BookId = tagged.Id };
            analysis.Complete(tagged.TimeOfUpdate, [], [topic.Key], new ReadingStyle([], [], ["cases"]));
            db.Books.Add(tagged);
            db.BookAnalyses.Add(analysis);
            db.Books.Add(new Book("Other", "", [], []));
            await db.SaveChangesAsync();
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();

            foreach (var term in new[] { "МАРКЕТ", "кейс" })
            {
                var query = $$"""
                    { books(search: "{{term}}", take: 5) { totalCount items { title } } }
                    """;
                var result = JObject.Parse((await executor.ExecuteAsync(query)).ToJson());
                Assert.That(result["errors"], Is.Null, result.ToString());
                var books = result["data"]["books"];
                Assert.That((int)books["totalCount"], Is.EqualTo(1), term);
                Assert.That((string)books["items"].Single()["title"], Is.EqualTo(tagged.Title), term);
            }
        });
    }

    [Test]
    public async Task SearchesTitlesAuthorsAndFullIsbnsBeforePaging()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var author = new Author("Ursula", "Le Guin");
            var first = new Book("First edition", "", [], [new BookAuthor(author)]) { Isbn = "0-8044 2957-x" };
            var second = new Book("Second edition", "", [], []) { Isbn = "9780306406157" };
            var third = new Book("Third edition", "", [], []);
            db.Books.AddRange(first, second, third);
            await db.SaveChangesAsync();
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();

            foreach (var (term, count, title) in new[]
            {
                ("080442957X", 1, first.Title),
                ("978-0-306-40615-7", 1, second.Title),
                ("978 0 306 40615 7", 1, second.Title),
                ("978030640615", 0, null),
                ("9780306406158", 0, null),
                ("uRsU", 1, first.Title),
                ("gUiN", 1, first.Title),
                ("Ursula Le Guin", 1, first.Title),
                ("tHiRd", 1, third.Title),
                ("EDITION", 3, first.Title)
            })
            {
                var query = $$"""
                    { books(search: "{{term}}", order: { title: ASC }, take: 1) {
                        totalCount items { title }
                    } }
                    """;
                var result = JObject.Parse((await executor.ExecuteAsync(query)).ToJson());
                Assert.That(result["errors"], Is.Null, result.ToString());
                var books = result["data"]["books"];
                Assert.That((int)books["totalCount"], Is.EqualTo(count), term);
                Assert.That((string)books["items"].FirstOrDefault()?["title"], Is.EqualTo(title), term);
            }
        });
    }
}
