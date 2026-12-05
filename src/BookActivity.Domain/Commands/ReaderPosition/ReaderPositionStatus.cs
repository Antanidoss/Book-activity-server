using System;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderPosition;

public enum ReaderPositionStatus
{
    Ok, Invalid, NotFound, Conflict
}
