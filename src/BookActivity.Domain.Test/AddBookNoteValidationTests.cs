using BookActivity.Domain.Commands.BookNoteCommands.AddBookNote;

namespace BookActivity.Domain.Test;

public class AddBookNoteValidationTests
{
    [TestCase(null, null, "4002")]
    [TestCase(" ", null, "4002")]
    [TestCase("a\0b", null, "4002")]
    [TestCase("ok", "page:\0", "4005")]
    [TestCase("bad\0", "page:\0", "4002")]
    public void InvalidInputReturnsFirstExistingErrorCode(string text, string location, string code)
    {
        var command = new AddBookNoteCommand(Guid.NewGuid(), text) { QuoteLocation = location };

        var result = new AddBookNoteCommandValidation().Validate(command);

        Assert.That(result.Errors.Single().ErrorCode, Is.EqualTo(code));
    }

    [Test]
    public void AcceptsMaximumTextLength()
    {
        var command = new AddBookNoteCommand(Guid.NewGuid(), new string('a', 3000));

        Assert.That(new AddBookNoteCommandValidation().Validate(command).IsValid, Is.True);
    }

    [Test]
    public void QuotePositionRequiresQuoteAndFileVersion()
    {
        var command = new AddBookNoteCommand(Guid.NewGuid(), "quote") { QuoteLocation = "page:1" };

        Assert.That(new AddBookNoteCommandValidation().Validate(command).Errors.Single().ErrorMessage,
            Is.EqualTo("Invalid quote location or file version."));
        command.IsQuote = true;
        command.QuoteFileVersion = Guid.NewGuid();
        Assert.That(new AddBookNoteCommandValidation().Validate(command).IsValid, Is.True);
    }
}
