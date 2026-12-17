using System;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderFiles;

public sealed record CreateReaderBook(
    Guid BookId, Guid UserId, ReaderUpload Upload, Guid[] ShelfIds = null) : IRequest<ReaderFileResult>;
