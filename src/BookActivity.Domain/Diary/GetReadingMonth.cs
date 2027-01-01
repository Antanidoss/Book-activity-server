using MediatR;
using System;

namespace BookActivity.Domain.Diary;

public sealed record GetReadingMonth(Guid UserId, DateOnly Month) : IRequest<ReadingMonth>;
