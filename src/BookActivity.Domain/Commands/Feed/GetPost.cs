using System;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record GetPost(Guid Id, Guid? ViewerId = null, bool AvatarUrls = false) : IRequest<FeedItem>;
