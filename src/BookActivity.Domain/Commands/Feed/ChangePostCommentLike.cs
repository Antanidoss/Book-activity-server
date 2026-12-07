using System;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record ChangePostCommentLike(Guid PostId, Guid CommentId, Guid UserId, bool Add) : IRequest<bool>;
