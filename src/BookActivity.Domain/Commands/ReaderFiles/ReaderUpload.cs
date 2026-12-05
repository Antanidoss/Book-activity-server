using System;
using System.IO;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderFiles;

public sealed record ReaderUpload(string FileName, long Length, Func<Stream> OpenReadStream);
