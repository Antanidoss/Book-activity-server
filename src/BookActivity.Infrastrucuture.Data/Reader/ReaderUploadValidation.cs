using System.IO;
using BookActivity.Domain.Commands.ReaderFiles;
using FluentValidation;

namespace BookActivity.Infrastructure.Data.Reader;

public sealed class ReaderUploadValidation : AbstractValidator<(ReaderUpload Upload, bool ValidateName)>
{
    public ReaderUploadValidation()
    {
        ClassLevelCascadeMode = CascadeMode.Stop;
        RuleFor(input => input.Upload)
            .Must(file => file != null && file.Length > 0 && file.Length <= ReaderFileValidation.MaxBytes)
            .WithMessage("Invalid file size.");
        RuleFor(input => input)
            .Must(input => !input.ValidateName
                || Path.GetFileName(input.Upload.FileName.Replace('\\', '/')).Length <= 255)
            .WithMessage("File name is too long.");
    }
}
