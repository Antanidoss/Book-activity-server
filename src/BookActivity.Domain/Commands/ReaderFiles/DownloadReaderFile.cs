using System;
using System.IO;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderFiles;

public sealed record DownloadReaderFile(Guid ActiveBookId, Guid UserId, Guid? Version) : IRequest<ReaderFileResult>;
