using System;
using System.IO;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderFiles;

public enum ReaderFileStatus
{
    Ok, Invalid, NotFound, Conflict
}
public sealed record ReaderUpload(string FileName, long Length, Func<Stream> OpenReadStream);
public sealed record ReaderFileData(Guid Version, string FileName, int? TotalNumberPages = null, byte[] Content = null);
public sealed record ReaderFileResult(ReaderFileStatus Status, string Message = null, ReaderFileData File = null, Guid ActiveBookId = default, string[] Errors = null);
public sealed record CreateReaderBook(Guid BookId, Guid UserId, ReaderUpload Upload) : IRequest<ReaderFileResult>;
public sealed record CreateCompletedBook(Guid BookId, Guid UserId) : IRequest<ReaderFileResult>;
public sealed record UploadReaderFile(Guid ActiveBookId, Guid UserId, ReaderUpload Upload, bool CreateOnly) : IRequest<ReaderFileResult>;
public sealed record DownloadReaderFile(Guid ActiveBookId, Guid UserId, Guid? Version) : IRequest<ReaderFileResult>;
public sealed record DeleteReaderFile(Guid ActiveBookId, Guid UserId, Guid? Version) : IRequest<ReaderFileResult>;
