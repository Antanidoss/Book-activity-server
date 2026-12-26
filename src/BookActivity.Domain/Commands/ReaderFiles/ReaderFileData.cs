using System;

namespace BookActivity.Domain.Commands.ReaderFiles;

public sealed record ReaderFileData(
    Guid Version, string FileName, int? TotalNumberPages = null, byte[] Content = null, int? FileLength = null);
