using System;
using System.Collections.Generic;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record GetGuestFeed(DateTime? Before, Guid? AfterId, string AfterType, bool AvatarUrls = false)
    : IRequest<IReadOnlyList<FeedItem>>;
