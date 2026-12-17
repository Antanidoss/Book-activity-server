using System;
using MediatR;

namespace BookActivity.Domain.Commands.Shelves;

public sealed record ListShelves(Guid UserId, Guid? BookId) : IRequest<ShelfSummary[]>;
