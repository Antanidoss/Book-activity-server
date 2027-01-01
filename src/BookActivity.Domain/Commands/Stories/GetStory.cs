using System;
using MediatR;

namespace BookActivity.Domain.Commands.Stories;

public sealed record GetStory(Guid Id, bool Admin) : IRequest<StoryDetails>;
