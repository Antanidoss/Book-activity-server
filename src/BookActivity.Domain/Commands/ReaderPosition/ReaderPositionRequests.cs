using System;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderPosition;

public enum ReaderPositionStatus
{
    Ok, Invalid, NotFound, Conflict
}
public sealed record ReaderPositionData(Guid Version, string FileName, string Position, Guid PositionVersion, bool ProgressRestorePending);
public sealed record ReaderPositionInput(Guid FileVersion, Guid PositionVersion, string Position, double Fraction, int? Page);
public sealed record ReaderPositionResult(ReaderPositionStatus Status, ReaderPositionData Data = null, Guid PositionVersion = default);
public sealed record GetReaderPosition(Guid ActiveBookId, Guid UserId) : IRequest<ReaderPositionResult>;
public sealed record UpdateReaderPosition(Guid ActiveBookId, Guid UserId, ReaderPositionInput Input) : IRequest<ReaderPositionResult>;
