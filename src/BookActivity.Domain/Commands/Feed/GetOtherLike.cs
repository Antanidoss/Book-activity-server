using System;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record GetOtherLike(string Type, Guid Id, Guid UserId) : IRequest<PostLikeResult>;
