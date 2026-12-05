using System;
using FluentValidation;

namespace BookActivity.Domain.Commands.ReaderNotes;

public sealed class ReaderNoteInputValidation : AbstractValidator<ReaderNoteInput>
{
    public ReaderNoteInputValidation(bool requireVersion)
    {
        ClassLevelCascadeMode = CascadeMode.Stop;
        RuleFor(input => input)
            .Must(input => input.Text?.Contains('\0') != true && input.Position?.Contains('\0') != true)
            .WithErrorCode(nameof(ReaderNoteStatus.InvalidContent));
        RuleFor(input => input)
            .Must(input => !string.IsNullOrWhiteSpace(input.Text) && input.Text.Length <= 30000 &&
                (input.Position == null || input.Position.Length <= 2048) &&
                (input.Position == null) == (input.FileVersion == null) &&
                (!requireVersion || (input.Version.HasValue && input.Version != Guid.Empty)))
            .WithErrorCode(nameof(ReaderNoteStatus.Invalid));
    }
}

public sealed class DeleteReaderNoteValidation : AbstractValidator<DeleteReaderNote>
{
    public DeleteReaderNoteValidation()
    {
        RuleFor(request => request.Version).NotNull().NotEqual(Guid.Empty);
    }
}
