using BookActivity.Domain.Commands.ReaderNotes;
using BookActivity.Domain.Commands.ReaderPosition;

namespace BookActivity.Domain.Test;

public class ReaderInputValidationTests
{
    [Test]
    public void ReaderNoteRejectsNullCharactersBeforeOtherErrors()
    {
        var validator = new ReaderNoteInputValidation(requireVersion: true);
        var result = validator.Validate(new ReaderNoteInput("\0", null, null, null));

        Assert.That(result.Errors[0].ErrorCode, Is.EqualTo(nameof(ReaderNoteStatus.InvalidContent)));
    }

    [Test]
    public void ReaderNoteChecksPositionPairAndUpdateVersion()
    {
        var validator = new ReaderNoteInputValidation(requireVersion: true);
        Assert.That(validator.Validate(new ReaderNoteInput("text", null, "page:1", Guid.NewGuid())).IsValid, Is.False);
        Assert.That(validator.Validate(new ReaderNoteInput("text", null, null, null)).IsValid, Is.False);
        Assert.That(validator.Validate(new ReaderNoteInput("text", null, null, Guid.NewGuid())).IsValid, Is.True);
    }

    [Test]
    public void ReaderNoteCreationAllowsMissingVersionButRejectsLongContent()
    {
        var validator = new ReaderNoteInputValidation(requireVersion: false);
        Assert.That(validator.Validate(new ReaderNoteInput("text", null, null, null)).IsValid, Is.True);
        Assert.That(validator.Validate(new ReaderNoteInput(new string('a', 30001), null, null, null)).IsValid, Is.False);
        Assert.That(validator.Validate(new ReaderNoteInput("text", Guid.NewGuid(), new string('a', 2049), null)).IsValid, Is.False);
    }

    [Test]
    public void ReaderNoteDeleteRequiresVersion()
    {
        var validator = new DeleteReaderNoteValidation();
        Assert.That(validator.Validate(new DeleteReaderNote(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null)).IsValid, Is.False);
        Assert.That(validator.Validate(new DeleteReaderNote(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.Empty)).IsValid, Is.False);
        Assert.That(validator.Validate(new DeleteReaderNote(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid())).IsValid, Is.True);
    }

    [Test]
    public void ReaderPositionRejectsInvalidProgressAndAcceptsValidInput()
    {
        var validator = new ReaderPositionInputValidation();
        var input = new ReaderPositionInput(Guid.NewGuid(), Guid.NewGuid(), "page:1", .5, 1);
        Assert.That(validator.Validate(new UpdateReaderPosition(Guid.NewGuid(), Guid.NewGuid(), input with
        {
            Fraction = double.NaN
        })).IsValid, Is.False);
        Assert.That(validator.Validate(new UpdateReaderPosition(Guid.NewGuid(), Guid.NewGuid(), input with
        {
            Page = 0
        })).IsValid, Is.False);
        Assert.That(validator.Validate(new UpdateReaderPosition(Guid.NewGuid(), Guid.NewGuid(), null)).IsValid, Is.False);
        Assert.That(validator.Validate(new UpdateReaderPosition(Guid.NewGuid(), Guid.NewGuid(), input)).IsValid, Is.True);
    }
}
