using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace BookActivity.Domain.Test.Performance;

internal static class AdRouteVisit
{
    private const string GraphQl = "/graphql";
    private const string CatalogQuery = """
        { books(skip: 0, take: 40, sort: NEWEST) {
            totalCount items { id title isActiveBook coverUrl openLibraryCoverId averageRating
                bookOpinionsCount bookAuthors { author { firstName surname } } }
        } }
        """;
    private const string DetailQuery = """
        query ($bookId: UUID!) {
            bookById: bookDetails(bookId: $bookId) { id title description isDescriptionMachineTranslated isbn
                isWanted isActiveBook coverUrl openLibraryCoverId hasOpinion averageRating bookOpinionsCount
                bookAuthors { author { id surname firstName } } bookCategories { category { id title } } }
        }
        """;

    private const string OpinionsQuery = """
        query ($bookId: UUID!) {
            bookOpinions(where: { bookId: { eq: $bookId } }, skip: 0, take: 8, order: { userId: ASC }) {
                totalCount items { user { id userName avatarDataBase64 } description hasLike hasDislike
                    bookId grade likesCount dislikesCount } }
        }
        """;
    private const string QuotesQuery = """
        query ($bookId: UUID!) {
            quotes(bookId: $bookId, skip: 0, take: 4) {
                totalCount items { id note bookId bookTitle bookCoverUrl bookOpenLibraryCoverId userId
                    userName likesCount hasLike activeBookId quoteFileVersion quoteLocation } }
        }
        """;

    public static async Task<(Guid ActiveBookId, Guid BookId, Guid UserId)?> RunAsync(
        HttpClient client, AdRouteMetrics metrics, string nickname, bool register, CancellationToken ct, TestAccountMail mail = null)
    {
        if (!await metrics.Measure("guest", () => client.GetAsync("/user/getCurrentUser", ct),
                expectedStatus: HttpStatusCode.Unauthorized))
        {
            return null;
        }

        Guid bookId = default;
        string cover = null;
        var listed = await metrics.Measure("catalog",
            () => client.PostAsJsonAsync(GraphQl, new { query = CatalogQuery }, ct), async response =>
            {
                var books = await ReadGraphQl(response, "books", ct);
                var items = books.GetProperty("items");
                Assert.That(items.GetArrayLength(), Is.GreaterThan(0));
                bookId = items[0].GetProperty("id").GetGuid();
                cover = items[0].GetProperty("coverUrl").GetString();
                Assert.That(cover, Does.StartWith($"/api/books/{bookId}/cover?v="));
            });
        if (!listed || !await metrics.Measure("cover", () => client.GetAsync(cover, ct)))
        {
            return null;
        }

        var opened = await metrics.Measure("detail",
            () => client.PostAsJsonAsync(GraphQl, new { query = DetailQuery, variables = new { bookId } }, ct),
            async response =>
            {
                var books = await ReadGraphQl(response, "bookById", ct);
                Assert.That(books.GetArrayLength(), Is.EqualTo(1));
                Assert.That(books[0].GetProperty("id").GetGuid(), Is.EqualTo(bookId));
            });
        if (!opened)
        {
            return null;
        }

        Task<bool> ReadSection(string field, string query) => metrics.Measure(field,
            () => client.PostAsJsonAsync(GraphQl, new { query, variables = new { bookId } }, ct), async response =>
            {
                var section = await ReadGraphQl(response, field, ct);
                var count = section.GetProperty("items").GetArrayLength();
                Assert.That(section.GetProperty("totalCount").GetInt32(), Is.GreaterThanOrEqualTo(count));
            });

        var sections = await Task.WhenAll(
            ReadSection("bookOpinions", OpinionsQuery), ReadSection("quotes", QuotesQuery));
        if (!sections.All(ok => ok) || !register)
        {
            return null;
        }

        var email = $"{nickname}@example.test";
        const string password = "RouteFixture123!";
        if (!await metrics.Measure("code", () => client.PostAsJsonAsync("/user/email/registration", new { email }, ct),
            expectedStatus: HttpStatusCode.NoContent))
        {
            return null;
        }

        using var form = new MultipartFormDataContent
        {
            { new StringContent(mail.Codes[email]), "verificationCode" },
            { new StringContent(nickname), "nickname" },
            { new StringContent(email), "email" },
            { new StringContent(password), "password" }
        };
        if (!await metrics.Measure("signup", () => client.PostAsync("/user/add", form, ct)))
        {
            return null;
        }

        Guid userId = default;
        var loggedIn = await metrics.Measure("login",
            () => client.PostAsJsonAsync("/user/authentication", new { email, password, rememberMe = false }, ct),
            async response =>
            {
                var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
                Assert.That(json.GetProperty("success").GetBoolean(), Is.True);
                var result = json.GetProperty("result");
                Assert.That(result.GetProperty("email").GetString(), Is.EqualTo(email));
                userId = result.GetProperty("userId").GetGuid();
                var cookie = response.Headers.GetValues("Set-Cookie")
                    .Single(value => value.StartsWith("__Host-BookActivity.Session=", StringComparison.Ordinal));
                client.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
            });
        if (!loggedIn)
        {
            return null;
        }

        Guid activeBookId = default;
        var saved = await metrics.Measure("first-book", () => client.PostAsJsonAsync("/api/reader/paper",
            new
            {
                bookId,
                totalPages = 200,
                currentPage = 1
            }, ct), async response =>
            {
                var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
                activeBookId = json.GetProperty("activeBookId").GetGuid();
                Assert.That(activeBookId, Is.Not.EqualTo(Guid.Empty));
            });
        return saved ? (activeBookId, bookId, userId) : null;
    }

    private static async Task<JsonElement> ReadGraphQl(HttpResponseMessage response, string field, CancellationToken ct)
    {
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        if (json.TryGetProperty("errors", out var errors))
        {
            throw new InvalidDataException(errors.ToString());
        }

        return json.GetProperty("data").GetProperty(field);
    }
}
