using System;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record AddPostComment(Guid PostId, Guid UserId, Guid? ParentId, string Text) : IRequest<bool>
{
    public Guid Id { get; } = Guid.NewGuid();
}
