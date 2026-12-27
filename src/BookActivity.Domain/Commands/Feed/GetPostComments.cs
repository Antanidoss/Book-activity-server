using System;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record GetPostComments(Guid PostId, Guid? UserId = null, int Skip = 0, Guid? Focus = null,
    bool AvatarUrls = false)
    : IRequest<PostCommentPage>;
