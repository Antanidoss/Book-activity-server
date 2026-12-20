using System;
using MediatR;

namespace BookActivity.Domain.Commands.AppUserCommands.FavoriteCategories;

public sealed record SetFavoriteCategories(Guid UserId, Guid[] CategoryIds) : IRequest<bool>;
