using System;
using MediatR;

namespace BookActivity.Domain.Commands.Shelves;

public sealed record CreateShelf(Guid UserId, string Name, Guid? BookId) : IRequest<ShelfStatus>
{
    public Guid Id { get; } = Guid.NewGuid();
}
