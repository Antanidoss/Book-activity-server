using System;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderPosition;

public sealed record ReaderPositionData(Guid Version, string FileName, string Position, Guid PositionVersion,
    bool ProgressRestorePending, int ReadingNumber, string BookTitle);
