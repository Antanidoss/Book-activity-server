using BookActivity.Domain.Commands.BookCommands.AddBook;

namespace BookActivity.Domain.Test;

public class BookIsbnTests
{
    [TestCase(null, true)]
    [TestCase("978-0-306-40615-7", true)]
    [TestCase("0306406152", true)]
    [TestCase("9780306406158", false)]
    [TestCase("123", false)]
    public void ValidatesOptionalIsbn(string isbn, bool valid)
    {
        var command = new AddBookCommand { Isbn = isbn };
        var result = new AddBookCommandValidation().Validate(command);
        Assert.That(result.Errors.Any(error => error.PropertyName == "Isbn"), Is.EqualTo(!valid));
    }
}
