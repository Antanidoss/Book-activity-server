using System;
using MediatR;

namespace BookActivity.Domain.Commands.ReadingTimers;

public sealed record RecordReaderActivity(Guid UserId, Guid ActiveBookId, Guid FileVersion,
    int ReadingNumber, Guid SessionId, int Seconds) : IRequest<TimerResult>;
