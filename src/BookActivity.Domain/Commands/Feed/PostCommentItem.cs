using System;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record PostCommentItem(Guid Id, Guid UserId, string UserName, Guid? ParentId, string Text, DateTime CreatedAt, string AvatarDataBase64, int LikesCount, bool HasLike);
