using System;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record MarkFeedViews(Guid UserId, ViewInput[] Items) : IRequest<bool>;
