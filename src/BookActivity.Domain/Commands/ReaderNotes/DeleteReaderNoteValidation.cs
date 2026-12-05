using System;
using FluentValidation;

namespace BookActivity.Domain.Commands.ReaderNotes;

public sealed class DeleteReaderNoteValidation : AbstractValidator<DeleteReaderNote>
{
    public DeleteReaderNoteValidation()
    {
        RuleFor(request => request.Version).NotNull().NotEqual(Guid.Empty);
    }
}
