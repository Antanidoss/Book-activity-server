using System;
using System.Collections.Generic;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record GetPosts(Guid UserId, DateTime? Before = null, Guid? AfterId = null, Guid? ViewerId = null)
    : IRequest<IReadOnlyList<FeedItem>>;
