using System;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record ChangePostLike(Guid PostId, Guid UserId, bool Add) : IRequest<bool>;
