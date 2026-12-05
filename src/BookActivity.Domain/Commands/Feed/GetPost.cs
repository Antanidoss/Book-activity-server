using System;
using System.Collections.Generic;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record GetPost(Guid Id) : IRequest<FeedItem>;
