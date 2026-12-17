using System;
using MediatR;

namespace BookActivity.Domain.Diary;

public sealed record SaveGoals(Guid UserId, GoalsInput Input) : IRequest<bool>;
