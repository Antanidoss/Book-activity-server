using System;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderPosition;

public sealed record GetReaderPosition(Guid ActiveBookId, Guid UserId) : IRequest<ReaderPositionResult>;
