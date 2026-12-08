using System.Text;
using BookActivity.Initialization;

namespace BookActivity.Domain.Test;

public class OpenLibraryDumpTests
{
    [Test]
    public async Task SelectsRussianEditionsAndSkipsMissingWork()
    {
        const string rows = """
            /type/edition	/books/OL1M	1	2026-01-01	{"title":"Книга","languages":[{"key":"/languages/rus"}],"works":[{"key":"/works/OL1W"}]}
            /type/edition	/books/OL2M	1	2026-01-01	{"title":"English","languages":[{"key":"/languages/eng"}],"works":[{"key":"/works/OL2W"}]}
            /type/edition	/books/OL3M	1	2026-01-01	{"title":"Без произведения","languages":[{"key":"/languages/rus"}]}
            /type/edition	/books/OL4M	1	2026-01-01	{"title":"Russkaia kniga","languages":[{"key":"/languages/rus"}],"works":[{"key":"/works/OL4W"}]}
            """;
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(rows));
        var editions = await OpenLibraryDump.ReadRussianEditionsAsync(input, 100, CancellationToken.None);
        Assert.That(editions.Select(e => e.WorkKey), Is.EqualTo(new[] { "/works/OL1W" }));
        Assert.That(editions[0].Title, Is.EqualTo("Книга"));
    }

    [Test]
    public async Task CountsDistinctWorksTowardLimit()
    {
        const string rows = """
            /type/edition	/books/OL1M	1	date	{"title":"Первое","languages":[{"key":"/languages/rus"}],"works":[{"key":"/works/OL1W"}]}
            /type/edition	/books/OL2M	1	date	{"title":"Повтор","languages":[{"key":"/languages/rus"}],"works":[{"key":"/works/OL1W"}]}
            /type/edition	/books/OL3M	1	date	{"title":"Второе","languages":[{"key":"/languages/rus"}],"works":[{"key":"/works/OL2W"}]}
            /type/edition	/books/OL4M	1	date	{"title":"Третье","languages":[{"key":"/languages/rus"}],"works":[{"key":"/works/OL3W"}]}
            """;
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(rows));
        var editions = await OpenLibraryDump.ReadRussianEditionsAsync(input, 2, CancellationToken.None);
        Assert.That(editions.Select(e => e.WorkKey), Is.EqualTo(new[] { "/works/OL1W", "/works/OL2W" }));
    }

    [Test]
    public async Task SkipsAlreadyImportedWorksBeforeApplyingLimit()
    {
        const string rows = """
            /type/edition	/books/OL1M	1	date	{"title":"Первое","languages":[{"key":"/languages/rus"}],"works":[{"key":"/works/OL1W"}]}
            /type/edition	/books/OL2M	1	date	{"title":"Второе","languages":[{"key":"/languages/rus"}],"works":[{"key":"/works/OL2W"}]}
            """;
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(rows));
        var editions = await OpenLibraryDump.ReadRussianEditionsAsync(input, 1, CancellationToken.None,
            new HashSet<string> { "/works/OL1W" });
        Assert.That(editions.Single().WorkKey, Is.EqualTo("/works/OL2W"));
    }

    [Test]
    public async Task ReadsOnlyRequestedRecordsFromDump()
    {
        const string rows = """
            /type/work	/works/OL1W	1	date	{"title":"Первое"}
            /type/work	/works/OL2W	1	date	{"title":"Второе"}
            """;
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(rows));
        var records = await OpenLibraryDump.ReadRecordsAsync(input,
            new HashSet<string> { "/works/OL2W" }, CancellationToken.None);
        Assert.That(records.Keys, Is.EquivalentTo(new[] { "/works/OL2W" }));
        Assert.That(records["/works/OL2W"].GetProperty("title").GetString(), Is.EqualTo("Второе"));
    }

    [Test]
    public async Task FindsExistingEditionAfterNewBookLimit()
    {
        const string rows = """
            /type/edition	/books/OL1M	1	date	{"title":"Новая","languages":[{"key":"/languages/rus"}],"works":[{"key":"/works/OL1W"}]}
            /type/edition	/books/OL2M	1	date	{"title":"Обновлённая","covers":[123],"languages":[{"key":"/languages/rus"}],"works":[{"key":"/works/OL2W"}]}
            """;
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(rows));
        var editions = await OpenLibraryDump.ReadRussianEditionsAsync(input, 1, CancellationToken.None,
            new HashSet<string> { "/works/OL2W" }, new Dictionary<string, string> { ["/books/OL2M"] = "/works/OL2W" });
        Assert.That(editions.Select(x => x.WorkKey), Is.EquivalentTo(new[] { "/works/OL1W", "/works/OL2W" }));
        Assert.That(editions.Single(x => x.WorkKey == "/works/OL2W").CoverId, Is.EqualTo(123));
    }

    [Test]
    public void UpdatesOnlyValuesThatHaveNotBeenEdited()
    {
        Assert.That(OpenLibraryDump.Reconcile("old source", "old source", "new source"), Is.EqualTo("new source"));
        Assert.That(OpenLibraryDump.Reconcile("administrator edit", "old source", "new source"),
            Is.EqualTo("administrator edit"));
        Assert.That(OpenLibraryDump.Reconcile("old source", "old source", null), Is.EqualTo("old source"));
    }
}
