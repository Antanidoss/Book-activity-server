using System;
using MediatR;

namespace BookActivity.Domain.Commands.ReadingTimers;

public sealed record ReadingTimer(
    Guid UserId,
    TimerAction Action,
    Guid ActiveBookId = default,
    Guid SessionId = default,
    int Version = 0,
    int? CurrentPage = null,
    DateTimeOffset? ExpectedUpdate = null) : IRequest<TimerResult>;
