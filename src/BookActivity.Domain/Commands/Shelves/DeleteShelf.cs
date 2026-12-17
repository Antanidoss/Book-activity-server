using System;
using MediatR;

namespace BookActivity.Domain.Commands.Shelves;

public sealed record DeleteShelf(Guid UserId, Guid ShelfId) : IRequest<ShelfStatus>;
