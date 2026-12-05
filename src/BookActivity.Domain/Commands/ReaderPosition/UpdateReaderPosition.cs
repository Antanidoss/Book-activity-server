using System;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderPosition;

public sealed record UpdateReaderPosition(Guid ActiveBookId, Guid UserId,
    ReaderPositionInput Input) : IRequest<ReaderPositionResult>;
