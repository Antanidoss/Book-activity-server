using BookActivity.Initialization;

namespace BookActivity.Domain.Test;

public class OpenLibraryParsingTests
{
    [TestCase("Drama", "Fiction", "Художественная литература")]
    [TestCase("Biography", "Adventure stories", "Приключения")]
    [TestCase("Poetry", "Adventure fiction", "Приключения")]
    [TestCase("English drama (Tragedy)", "Historical fiction", "Пьесы")]
    [TestCase("Literary memoir", "Science fiction", "Биографии и мемуары")]
    public void InterpretsOnlyExplicitGenreHeadings(string subject, string other, string expected)
    {
        var source = OpenLibraryImportTests.Document(1, "Книга") with
        {
            Subjects = [subject, other]
        };
        Assert.That(source.ToBook()!.Categories, Is.EqualTo(new[] { expected }));
    }

    [TestCase("Роман [книга](https://openlibrary.org/works/OL262438W)", true)]
    [TestCase("English [book](https://example.org/русская-длинная-ссылка-на-книгу)", false)]
    public void DetectsLanguageFromProseOutsideWebAddresses(string description, bool russian)
    {
        Assert.That(OpenLibraryBook.HasRussianDescription(description), Is.EqualTo(russian));
    }
}
