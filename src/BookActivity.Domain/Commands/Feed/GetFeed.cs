using System;
using System.Collections.Generic;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record GetFeed(
    Guid UserId, bool Seen, ViewInput[] Exclude, Guid? SessionId = null, DateTime? Before = null,
    bool AvatarUrls = false)
    : IRequest<IReadOnlyList<FeedItem>>;
