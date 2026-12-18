using System;
using MediatR;

namespace BookActivity.Domain.Commands.Shelves;

public sealed record RenameShelf(Guid UserId, Guid ShelfId, string Name, bool? IsPublic) : IRequest<ShelfStatus>;
