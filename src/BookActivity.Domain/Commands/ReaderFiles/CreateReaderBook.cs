using System;
using System.IO;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderFiles;

public sealed record CreateReaderBook(Guid BookId, Guid UserId, ReaderUpload Upload) : IRequest<ReaderFileResult>;
