using System;
using System.IO;

namespace BookActivity.Domain.Commands.ReaderFiles;

public sealed record ReaderUpload(string FileName, long Length, Func<Stream> OpenReadStream);
