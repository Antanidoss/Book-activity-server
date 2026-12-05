using BookActivity.Domain.Commands.AuthorCommands.AddAuthor;

namespace BookActivity.Domain.Test;

public class AddAuthorCommandValidationTests
{
    [TestCase(null, "Surname")]
    [TestCase("   ", "Surname")]
    [TestCase("First", null)]
    [TestCase("First", "   ")]
    [TestCase("nul", "Surname")]
    [TestCase("First", "nul")]
    [TestCase("long", "Surname")]
    [TestCase("First", "long")]
    public void RejectsInvalidNameWithExistingErrorCode(string first, string surname)
    {
        var command = new AddAuthorCommand
        {
            FirstName = Name(first),
            Surname = Name(surname)
        };

        Assert.That(command.IsValid(), Is.False);
        Assert.That(command.ValidationResult.Errors, Has.Count.EqualTo(1));
        Assert.That(command.ValidationResult.Errors[0].ErrorCode, Is.EqualTo("4004"));
        Assert.That(command.ValidationResult.Errors[0].PropertyName, Is.EqualTo("FirstName"));
    }

    [Test]
    public void AcceptsFiftyCharacterNames()
    {
        var command = new AddAuthorCommand { FirstName = new string('a', 50), Surname = new string('b', 50) };

        Assert.That(command.IsValid(), Is.True);
    }

    private static string Name(string value) => value switch
    {
        "nul" => "a\0b",
        "long" => new string('a', 51),
        _ => value
    };
}
