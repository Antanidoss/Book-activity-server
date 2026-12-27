using System;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderFiles;

public sealed record DownloadReaderFile(
    Guid ActiveBookId, Guid UserId, Guid? Version, (int Offset, int Count)? Range = null) : IRequest<ReaderFileResult>;
