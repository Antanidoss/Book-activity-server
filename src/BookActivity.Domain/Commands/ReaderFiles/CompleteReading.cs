using System;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderFiles;

public sealed record CompleteReading(Guid ActiveBookId, Guid UserId, DateTimeOffset ExpectedUpdate)
    : IRequest<ReaderFileResult>;
