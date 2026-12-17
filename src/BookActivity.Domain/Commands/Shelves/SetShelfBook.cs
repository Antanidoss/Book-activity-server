using System;
using MediatR;

namespace BookActivity.Domain.Commands.Shelves;

public sealed record SetShelfBook(Guid UserId, Guid ShelfId, Guid BookId, bool Add) : IRequest<ShelfStatus>;
