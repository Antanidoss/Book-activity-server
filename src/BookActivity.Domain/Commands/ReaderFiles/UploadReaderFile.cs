using System;
using System.IO;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderFiles;

public sealed record UploadReaderFile(Guid ActiveBookId, Guid UserId, ReaderUpload Upload,
    bool CreateOnly) : IRequest<ReaderFileResult>;
