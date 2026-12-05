using System;
using System.IO;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderFiles;

public sealed record ReaderFileResult(
    ReaderFileStatus Status, string Message = null, ReaderFileData File = null,
    Guid ActiveBookId = default, string[] Errors = null);
