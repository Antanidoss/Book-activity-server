using System;
using System.Collections.Generic;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record GetPosts(
    Guid UserId,
    DateTime? Before = null,
    Guid? AfterId = null,
    Guid? ViewerId = null,
    int Take = GetPosts.MaxTake,
    bool AvatarUrls = false) : IRequest<IReadOnlyList<FeedItem>>
{
    public const int MaxTake = 20;
}
