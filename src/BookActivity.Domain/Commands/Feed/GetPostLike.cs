using System;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record GetPostLike(Guid PostId, Guid UserId) : IRequest<PostLikeResult>;
