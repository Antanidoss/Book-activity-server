using BookActivity.Domain.Commands.ReaderFiles;
using BookActivity.Infrastructure.Data.Reader;

namespace BookActivity.Domain.Test;

public class ReaderUploadValidationTests
{
    [Test]
    public void UploadValidatesSizeBeforeName()
    {
        var validator = new ReaderUploadValidation();
        ReaderUpload file = null;
        Assert.That(validator.Validate((file, true)).Errors.Single().ErrorMessage, Is.EqualTo("Invalid file size."));
        file = new ReaderUpload(new string('a', 256), 0, null);
        Assert.That(validator.Validate((file, true)).Errors.Single().ErrorMessage, Is.EqualTo("Invalid file size."));
        file = new ReaderUpload(new string('a', 256), 1, null);
        Assert.That(validator.Validate((file, true)).Errors.Single().ErrorMessage, Is.EqualTo("File name is too long."));
        Assert.That(validator.Validate((file, false)).IsValid, Is.True);
        file = new ReaderUpload("book.pdf", ReaderFileValidation.MaxBytes, null);
        Assert.That(validator.Validate((file, true)).IsValid, Is.True);
        file = new ReaderUpload("book.pdf", ReaderFileValidation.MaxBytes + 1L, null);
        Assert.That(validator.Validate((file, true)).IsValid, Is.False);
    }

    [Test]
    public void DeleteRequiresVersion()
    {
        var validator = new DeleteReaderFileValidation();
        Assert.That(validator.Validate(new DeleteReaderFile(Guid.NewGuid(), Guid.NewGuid(), null)).IsValid, Is.False);
        Assert.That(validator.Validate(new DeleteReaderFile(Guid.NewGuid(), Guid.NewGuid(), Guid.Empty)).IsValid, Is.False);
        Assert.That(validator.Validate(new DeleteReaderFile(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid())).IsValid, Is.True);
    }

    [Test]
    public void ContentRequiresSupportedFileSignature()
    {
        var validator = new ReaderFileContentValidation();
        Assert.That(validator.Validate(("book.pdf", "%PDF-1.7"u8.ToArray())).IsValid, Is.True);
        Assert.That(validator.Validate(("book.pdf", "invalid"u8.ToArray())).Errors.Single().ErrorMessage,
            Is.EqualTo("Invalid or unsupported file."));
    }
}
