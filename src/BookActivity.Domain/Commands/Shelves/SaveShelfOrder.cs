using System;
using MediatR;

namespace BookActivity.Domain.Commands.Shelves;

public sealed record SaveShelfOrder(Guid UserId, string[] Order) : IRequest<ShelfStatus>;
