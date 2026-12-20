using System;

namespace BookActivity.Domain.Commands.ReaderPosition;

public sealed record ReaderPositionResult(ReaderPositionStatus Status, ReaderPositionData Data = null,
    Guid PositionVersion = default);
