using MediatR;
using System;

namespace BookActivity.Domain.Diary;

public sealed record SaveReadingTimeZone(Guid UserId, string TimeZone) : IRequest<bool>;
