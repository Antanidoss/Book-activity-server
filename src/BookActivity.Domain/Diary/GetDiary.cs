using System;
using MediatR;

namespace BookActivity.Domain.Diary;

public sealed record GetDiary(Guid UserId, Guid[] ActiveBookIds = null) : IRequest<DiarySummary>;
