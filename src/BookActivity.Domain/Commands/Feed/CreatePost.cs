using System;
using System.Collections.Generic;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record CreatePost(Guid UserId, string Content, Guid? BookId, Guid[] BookIds = null) : IRequest<bool>;
