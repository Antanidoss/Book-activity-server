using System;
using MediatR;

namespace BookActivity.Domain.Commands.Shelves;

public sealed record GetShelfLayout(Guid UserId) : IRequest<ShelfLayout>;
