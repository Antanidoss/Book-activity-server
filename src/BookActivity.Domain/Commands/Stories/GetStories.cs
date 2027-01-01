using System;
using MediatR;

namespace BookActivity.Domain.Commands.Stories;

public sealed record GetStories(Guid? UserId, bool Archive) : IRequest<StorySummary[]>;
