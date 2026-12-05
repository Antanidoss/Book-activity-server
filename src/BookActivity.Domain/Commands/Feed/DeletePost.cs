using System;
using System.Collections.Generic;
using MediatR;

namespace BookActivity.Domain.Commands.Feed;

public sealed record DeletePost(Guid UserId, Guid Id) : IRequest<bool>;
