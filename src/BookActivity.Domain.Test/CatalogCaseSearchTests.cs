using BookActivity.Common.Test;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public class CatalogCaseSearchTests : BaseTest
{
    [Test]
    public async Task CatalogFiltersIgnoreCaseIncludingNestedAuthors()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var author = await DbDataCreator.CreateAuthorAsync(db, "Лев", "Толстой");
            author.OriginalName = "Lev Tolstoy";
            await db.SaveChangesAsync();
            await DbDataCreator.CreateCategoryAsync(db, "Фантастика");
            await DbDataCreator.CreateBookAsync(db, "Война и мир", authorIds: new[] { author.Id });
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            foreach (var query in new[]
            {
                "{ categories(where: { title: { contains: \"ФАНТА\" } }) { items { title } } }",
                "{ authors(where: { firstName: { contains: \"ЛЕВ\" } }) { items { firstName } } }",
                "{ authors(where: { surname: { contains: \"ТОЛСТ\" } }) { items { surname } } }",
                """
                { authors(where: { or: [
                    { firstName: { contains: "TOLST" } }
                    { surname: { contains: "TOLST" } }
                    { originalName: { contains: "TOLST" } }
                ] }, take: 4) { items { id firstName surname } } }
                """,
                "{ books(where: { title: { contains: \"ВОЙНА\" } }) { items { title } } }",
                "{ books(where: { bookAuthors: { some: { author: { surname: { contains: \"ТОЛСТ\" } } } } }) { items { title } } }"
            })
            {
                var result = await executor.ExecuteAsync(query);
                var json = Newtonsoft.Json.Linq.JObject.Parse(result.ToJson());
                Assert.That(json["errors"], Is.Null, json.ToString());
                Assert.That((Newtonsoft.Json.Linq.JArray)json["data"].First.First["items"], Has.Count.EqualTo(1), query);
            }
        });
    }
}
