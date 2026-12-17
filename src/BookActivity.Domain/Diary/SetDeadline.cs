using System;
using MediatR;

namespace BookActivity.Domain.Diary;

public sealed record SetDeadline(Guid UserId, Guid ActiveBookId, DeadlineInput Input) : IRequest<bool>;
