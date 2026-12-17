using System;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record GetReadingMemory(Guid UserId) : IRequest<ReadingMemory>;
