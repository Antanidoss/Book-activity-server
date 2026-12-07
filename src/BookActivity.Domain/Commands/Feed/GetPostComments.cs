using System;
using System.Collections.Generic;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record GetPostComments(Guid PostId, Guid? UserId = null) : IRequest<IReadOnlyList<PostCommentItem>>;
