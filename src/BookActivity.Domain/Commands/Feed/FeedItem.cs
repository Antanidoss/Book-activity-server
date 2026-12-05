using System;
using System.Collections.Generic;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record FeedItem(
    string Type, Guid Id, Guid UserId, string UserName, string Content, DateTime CreatedAt,
    Guid? BookId, string BookTitle, bool Following, bool Relevant, float? Grade = null);
