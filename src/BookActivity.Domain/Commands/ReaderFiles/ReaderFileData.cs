using System;
using System.IO;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderFiles;

public sealed record ReaderFileData(Guid Version, string FileName, int? TotalNumberPages = null, byte[] Content = null);
