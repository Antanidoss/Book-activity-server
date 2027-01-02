using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;

namespace BookActivity.Domain.Test;

public class CatalogPagingTests : BaseTest
{
    private static async Task<JToken> Query(IServiceProvider services, string query, Dictionary<string, object> variables = null)
    {
        var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
        var response = await executor.ExecuteAsync(OperationRequestBuilder.New().SetDocument(query)
            .SetVariableValues(variables ?? []).Build());
        var error = response.ExpectOperationResult().Errors?.FirstOrDefault()?.Exception;
        var result = JObject.Parse(response.ToJson());
        Assert.That(result["errors"], Is.Null, error?.ToString() ?? result["errors"]?.ToString());
        return result["data"].First.First;
    }

    [Test]
    public Task OnlyPublishedEditionsMatchTheReadableFilter() =>
        WithServicesAsync(async (services, db) =>
        {
            var edition = new PublicEdition { Id = Guid.NewGuid(), Content = [1], Source = "test" };
            var book = new Book("Shared", "", [], []) { PublicEditionId = edition.Id };
            db.PublicEditions.Add(edition);
            db.Books.AddRange(book, new Book("Unavailable", "", [], []));
            await db.SaveChangesAsync();

            var page = await Query(services, """
                { books(where: { publicEditionId: { neq: null } }) { totalCount items { publicEditionId title } } }
                """);
            Assert.That((int)page["totalCount"], Is.EqualTo(1));
            Assert.That((string)page["items"][0]["title"], Is.EqualTo("Shared"));
            var details = await Query(services, $$"""
                { bookDetails(bookId: "{{book.Id}}") { publicEditionId } }
                """);
            Assert.That(Guid.Parse((string)details[0]["publicEditionId"]), Is.EqualTo(edition.Id));
        });

    [Test]
    public Task CountsRespectNestedVariablesAndAliasesAndAreOptional() =>
        WithServicesAsync(async (services, db) =>
        {
            var book = new Book("Only", "", [], []);
            db.Books.Add(book);
            await db.SaveChangesAsync();
            const string page = """
                query ($filter: BookFilterInput) {
                    result: books(where: $filter) { count: totalCount }
                }
                """;
            Task<JToken> Count(Guid id) => Query(services, page, new()
            {
                ["filter"] = new Dictionary<string, object>
                {
                    ["and"] = new object[] { new Dictionary<string, object>
                    {
                        ["id"] = new Dictionary<string, object> { ["eq"] = id.ToString() }
                    } }
                }
            });
            Assert.That((int)(await Count(book.Id))["count"], Is.EqualTo(1));
            Assert.That((int)(await Count(Guid.NewGuid()))["count"], Is.Zero);
            const string nested = """
                query ($id: UUID!) { books(where: {id: {eq: $id}}) { totalCount } }
                """;
            Assert.That((int)(await Query(services, nested, new()
            {
                ["id"] = book.Id.ToString()
            }))["totalCount"], Is.EqualTo(1));
            Assert.That((int)(await Query(services, nested, new()
            {
                ["id"] = Guid.NewGuid().ToString()
            }))["totalCount"], Is.Zero);
            using var sql = new SqlCapture(db.Database.GetDbConnection().Database);
            await Count(book.Id);
            Assert.That(sql.Commands, Is.Empty);
            await Query(services, "{ books(take: 1) { items { title } } }");
            Assert.That(sql.Commands.Single(), Does.Not.Contain("count("));
        });

    [Test]
    public Task RatingCountIsSharedAcrossPagesUntilAnOpinionChanges() =>
        WithServicesAsync(async (services, db) =>
        {
            var books = Enumerable.Range(1, 3).Select(i => new Book($"Novel {i}", "", [], [])).ToArray();
            db.Books.AddRange(books);
            db.BookOpinions.AddRange(books.Take(2).Select(b => new BookOpinion(4, "", _currentUser.Id, b.Id)));
            await db.SaveChangesAsync();

            const string page = """
                { books(averageRatingFrom: 4, sort: NEWEST, skip: 0, take: 1) {
                    totalCount pageInfo { hasNextPage hasPreviousPage } items { id title }
                } }
                """;
            var first = await Query(services, page);
            Assert.That((int)first["totalCount"], Is.EqualTo(2));
            Assert.That((bool)first["pageInfo"]["hasNextPage"], Is.True);
            using var sql = new SqlCapture(db.Database.GetDbConnection().Database);
            var next = await Query(services, page.Replace("skip: 0", "skip: 1"));
            Assert.That((int)next["totalCount"], Is.EqualTo(2));
            Assert.That((bool)next["pageInfo"]["hasNextPage"], Is.False);
            Assert.That((bool)next["pageInfo"]["hasPreviousPage"], Is.True);
            Assert.That((string)next["items"][0]["id"], Is.Not.EqualTo((string)first["items"][0]["id"]));
            Assert.That(sql.Commands.Count(c => c.Contains("HAVING")), Is.EqualTo(1));

            db.BookOpinions.Add(new BookOpinion(5, "", _currentUser.Id, books[2].Id));
            await db.SaveChangesAsync();
            Assert.That((int)(await Query(services, page))["totalCount"], Is.EqualTo(3));
            Assert.That((int)(await Query(services, page.Replace("From: 4", "From: 5")))["totalCount"], Is.EqualTo(1));
        });

    [Test]
    public Task ReaderPagesReuseOnlyMatchingCountsAndProjectPublicFields() =>
        WithServicesAsync(async (services, db) =>
        {
            var reader = new AppUser("friend", [1, 2, 3], "friend@example.com");
            db.Users.AddRange(reader, new AppUser("friend2", "friend2@example.com"));
            await db.SaveChangesAsync();

            const string query = """
                { users(search: "friend", onlyUnfollowed: true, take: 1, order: {userName: ASC}) {
                    totalCount items { userName avatarDataBase64 completedBookCount }
                } }
                """;
            using var sql = new SqlCapture(db.Database.GetDbConnection().Database);
            var result = await Query(services, query);
            Assert.That((int)result["totalCount"], Is.EqualTo(2));
            Assert.That((string)result["items"][0]["avatarDataBase64"], Is.EqualTo("AQID"));
            var next = await Query(services, query.Replace("take: 1", "skip: 1, take: 1"));
            Assert.That((string)next["items"][0]["userName"], Is.EqualTo("friend2"));
            Assert.That(sql.Commands.Count(c => c.Contains("TitleKey")), Is.EqualTo(3));
            Assert.That(sql.Commands.Any(c => c.Contains("PasswordHash")), Is.False);

            db.Subscriptions.Add(new Subscription(_currentUser.Id, reader.Id));
            await db.SaveChangesAsync();
            Assert.That((int)(await Query(services, query))["totalCount"], Is.EqualTo(1));
            Assert.That((int)(await Query(services, query.Replace("true", "false")))["totalCount"], Is.EqualTo(2));
            _currentUser.Id = Guid.NewGuid();
            Assert.That((int)(await Query(services, query))["totalCount"], Is.EqualTo(2));
        });

    [Test]
    public Task CompletedBookCountChangesOnCompletionAndRename()
        => WithServicesAsync(async (services, db) =>
        {
            var book = new Book("Lighthouse", "", [], []);
            var reading = new ActiveBook(book.Id, _currentUser.Id);
            db.Books.Add(book);
            db.ActiveBooks.Add(reading);
            await db.SaveChangesAsync();
            const string page = """{ users(completedBook: "Lighthouse") { totalCount } }""";
            Assert.That((int)(await Query(services, page))["totalCount"], Is.Zero);

            reading.ReadingFraction = 1;
            await db.SaveChangesAsync();
            Assert.That((int)(await Query(services, page))["totalCount"], Is.EqualTo(1));

            book.Title = "Harbor";
            await db.SaveChangesAsync();
            Assert.That((int)(await Query(services, page))["totalCount"], Is.Zero);
        });

    [Test]
    public Task AuthorSearchChecksTheWidthOfBothSourcesWithoutDuplicatingBooks() =>
        WithServicesAsync(async (services, db) =>
        {
            var author = new Author("Jane", "Smith");
            db.Books.AddRange(new Book("Smith", "", [], [new BookAuthor(author)]),
                new Book("Another", "", [], [new BookAuthor(author)]));
            await db.SaveChangesAsync();
            using var sql = new SqlCapture(db.Database.GetDbConnection().Database);
            var page = await Query(services, """{ books(search: "Smith", sort: NEWEST) { totalCount items { id } } }""");
            Assert.That((int)page["totalCount"], Is.EqualTo(2));
            Assert.That(page["items"].Count(), Is.EqualTo(2));
            Assert.That(sql.Commands.Any(c => c.Contains("TitleKey") && c.Contains("NameKey") && c.Contains("OFFSET")), Is.True);
        });
}
