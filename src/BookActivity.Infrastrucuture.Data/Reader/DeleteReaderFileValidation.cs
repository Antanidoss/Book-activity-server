using System;
using BookActivity.Domain.Commands.ReaderFiles;
using FluentValidation;

namespace BookActivity.Infrastructure.Data.Reader;

public sealed class DeleteReaderFileValidation : AbstractValidator<DeleteReaderFile>
{
    public DeleteReaderFileValidation()
    {
        RuleFor(request => request.Version).NotNull().NotEqual(Guid.Empty);
    }
}
