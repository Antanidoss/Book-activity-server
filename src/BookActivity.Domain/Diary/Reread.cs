using System;
using MediatR;

namespace BookActivity.Domain.Diary;

public sealed record Reread(Guid UserId, Guid ActiveBookId, int Number) : IRequest<bool>;
