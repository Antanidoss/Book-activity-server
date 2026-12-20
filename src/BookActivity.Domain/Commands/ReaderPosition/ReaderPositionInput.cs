using System;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderPosition;

public sealed record ReaderPositionInput(Guid FileVersion, Guid PositionVersion, string Position, double Fraction,
    int? Page, Guid? SessionId = null);
